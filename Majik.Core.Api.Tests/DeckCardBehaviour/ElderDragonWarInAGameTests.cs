using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>The Elder Dragon War as printed, in real games: every chapter from I, and from each chapter it can be
/// started at (CR 702.155, 715).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ElderDragonWarInAGameTests
{
    private const string War = "The Elder Dragon War";
    private const int Seed = 348736817;

    private static TestGame Seats(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new()),
        _ => new TestGame(carol: new(), dave: new()),
    };

    private static void Libraries(TestGame game)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < 12; i++) game.Place(player, "Forest", ZoneType.Library);
    }

    /// <summary>The player discards their first card at chapter II, then no more.</summary>
    private static void DiscardOne(TestGame game, Player player)
    {
        game.Script(player).QueueFromHand(hand => hand[0]);
        game.Script(player).QueueFromHand((ICard?)null);
    }

    private static async Task<Permanent> Cast(TestGame game, Player player, int chapter)
    {
        var war = (Permanent)game.Place(player, War, ZoneType.Hand);
        game.AddMana(player, "2RR");
        game.Script(player).QueueMode(chapter - 1);
        (await game.CastAsync(player, war)).Should().BeTrue();
        await game.ResolveAsync();
        return war;
    }

    private static int Lore(Permanent war) => war.Counters.Count(CounterType.Lore);

    private static List<Permanent> Dragons(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.IsToken && CurrentCharacteristics.HasSubtype(p, CardSubtype.Dragon))];

    // CR 702.155a: a player can be offered the card at any table size.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void APlayersGameAdmitsIt(int seats) =>
        CardPlayability.RefusedIn([War], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    // CR 715.2, 715.3, 715.4, 120.3, 608.2c, 111.3: the whole card at two and four seats.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryChapterFromTheFirst(int seats)
    {
        using var game = Seats(seats);
        Libraries(game);
        game.SetTurn(game.Alice);
        var opponents = game.Players.Skip(1).ToList();
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(game.Alice, "Island", ZoneType.Hand);
        var life = game.Players.ToDictionary(p => p, p => p.LifeTotal);
        var discards = game.Record<DiscardedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        DiscardOne(game, game.Alice);

        var war = await Cast(game, game.Alice, 1);

        Lore(war).Should().Be(1);
        game.Alice.LifeTotal.Should().Be(life[game.Alice]);
        opponents.Should().OnlyContain(p => p.LifeTotal == life[p] - 2);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        giant.Zone.Should().Be(ZoneType.Battlefield, "2 damage does not destroy a 3/3");
        discards.Should().BeEmpty();

        await game.RunTurnAsync(game.Alice, turn: 2);

        Lore(war).Should().Be(2);
        discards.Should().ContainSingle();
        card.Zone.Should().Be(ZoneType.Graveyard);
        draws.Should().HaveCount(2, "the turn's draw and the chapter's");
        Dragons(game.Alice).Should().BeEmpty();

        await game.RunTurnAsync(game.Alice, turn: 3);

        war.Zone.Should().Be(ZoneType.Graveyard);
        var dragon = Dragons(game.Alice).Should().ContainSingle().Which;
        (dragon.GetEffectivePower(), dragon.GetEffectiveToughness()).Should().Be((4, 4));
        CardColors.GetColors(dragon).Should().Equal(Majik.Core.ValueObjects.ManaColor.Red);
        dragon.HasEffectiveKeyword("Flying").Should().BeTrue();
        opponents.Should().OnlyContain(p => p.LifeTotal == life[p] - 2, "only chapter I deals damage");
    }

    // CR 702.155a, 715.3b: the skipped chapters never trigger.
    [Fact]
    public async Task StartedAtTwo_NoDamageAndTheDragonComesNextTurn()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var life = game.Bob.LifeTotal;
        var discards = game.Record<DiscardedEvent>();
        DiscardOne(game, game.Alice);

        var war = await Cast(game, game.Alice, 2);

        Lore(war).Should().Be(2);
        game.Bob.LifeTotal.Should().Be(life);
        discards.Should().ContainSingle();

        await game.RunTurnAsync(game.Alice, turn: 2);

        war.Zone.Should().Be(ZoneType.Graveyard);
        Dragons(game.Alice).Should().ContainSingle();
        game.Bob.LifeTotal.Should().Be(life);
    }

    [Fact]
    public async Task StartedAtThree_OnlyTheDragonAndThenTheSacrifice()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var held = game.Place(game.Alice, "Island", ZoneType.Hand);
        var life = game.Bob.LifeTotal;

        var war = await Cast(game, game.Alice, 3);

        war.Zone.Should().Be(ZoneType.Graveyard);
        Dragons(game.Alice).Should().ContainSingle();
        held.Zone.Should().Be(ZoneType.Hand);
        game.Bob.LifeTotal.Should().Be(life);
    }

    // CR 715.2: the counter added by proliferate crosses chapter II in the turn chapter I resolved.
    [Fact]
    public async Task ProliferateAfterTheDamageReachesChapterTwoTheSameTurn()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var war = await Cast(game, game.Alice, 1);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        DiscardOne(game, game.Alice);
        game.Script(game.Alice).QueueChoice(all => [.. all.Where(o => ReferenceEquals(o, war))]);

        await ScenarioKit.Cast(game, game.Alice, "Steady Progress", "2U");
        await game.ResolveAsync();

        Lore(war).Should().Be(2);
        discards.Should().ContainSingle();
    }

    // CR 109.5, 715.3: the new controller advances it, discards from their own hand and gets the Dragon.
    [Fact]
    public async Task ItsNewControllerHasTheLaterChapters()
    {
        using var game = new TestGame(carol: new());
        Libraries(game);
        game.SetTurn(game.Alice);
        var war = await Cast(game, game.Alice, 1);
        var mine = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Island", ZoneType.Hand);
        DiscardOne(game, game.Bob);
        using (game.Game.EnterScope()) war.ChangeController(game.Bob);

        await game.RunTurnAsync(game.Bob, turn: 2);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.Zone.Should().Be(ZoneType.Hand);

        await game.RunTurnAsync(game.Bob, turn: 3);

        Dragons(game.Bob).Should().ContainSingle();
        Dragons(game.Alice).Should().BeEmpty();
        war.Zone.Should().Be(ZoneType.Graveyard);
        war.Owner.Should().BeSameAs(game.Alice);
    }

    // CR 707.2, 702.155a: a token copy makes its own choice of chapter.
    [Fact]
    public async Task ATokenCopyChoosesItsOwnChapter()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var war = await Cast(game, game.Alice, 1);
        game.Script(game.Alice).QueueMode(2);

        Permanent copy;
        using (game.Game.EnterScope())
        {
            var asked = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
            copy = (await TokenFactory.CreateCopiesAsync(war, game.Alice, asked, 1, game.Services.Zones)).Single();
        }
        await game.ResolveAsync();

        Lore(war).Should().Be(1);
        copy.Zone.Should().NotBe(ZoneType.Battlefield, "it was chosen at its final chapter");
        Dragons(game.Alice).Should().ContainSingle();
    }

    // CR 400.7: returned to hand with chapter II on the stack: II still resolves, and the new object asks again.
    [Fact]
    public async Task ASagaReturnedUnderChapterTwoStartsAgain()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        var war = (Permanent)game.Place(game.Alice, War, ZoneType.Hand);
        game.Script(game.Alice).QueueMode(1);
        await game.EnterAsync(game.Alice, war);
        DiscardOne(game, game.Alice);
        var boomerang = game.Place(game.Alice, "Boomerang", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Script(game.Alice).QueueTargets([war]);
            return new PriorityAction.CastSpell(boomerang, []);
        });

        await game.ResolveAsync();

        war.Zone.Should().Be(ZoneType.Hand);
        discards.Should().ContainSingle("chapter II resolved after its Saga left");

        game.Script(game.Alice).QueueMode(2);
        game.AddMana(game.Alice, "2RR");
        (await game.CastAsync(game.Alice, war)).Should().BeTrue();
        await game.ResolveAsync();

        war.Zone.Should().Be(ZoneType.Graveyard, "it was started at III");
        Dragons(game.Alice).Should().ContainSingle();
    }

    // CR 603.3: a copy of the game carries the chapter, waiting or on the stack, and resolves it on its own cards.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public async Task ACopyOfTheGameResolvesTheChapter(int chapter, bool onStack)
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        var held = game.Place(game.Alice, "Island", ZoneType.Hand);
        var war = (Permanent)game.Place(game.Alice, War, ZoneType.Hand);
        var life = game.Bob.LifeTotal;
        game.Script(game.Alice).QueueMode(chapter - 1);
        await game.EnterAsync(game.Alice, war);
        if (onStack)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(Seed), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueFromHand(hand => hand[0]);
            agent.QueueFromHand((ICard?)null);
            return agent;
        }, game.Game.Services.Stack, game.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        var copies = fork.Game.PlayersAsSetUp;
        if (chapter == 1) copies[1].LifeTotal.Should().Be(life - 2);
        if (chapter == 2) fork.State.CardMap[held.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        if (chapter == 3)
        {
            Dragons(copies[0]).Should().ContainSingle();
            fork.State.CardMap[war.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        }

        game.Bob.LifeTotal.Should().Be(life, "the live game is untouched");
        held.Zone.Should().Be(ZoneType.Hand);
        war.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>A game saved at chapter II's discard question replays to the same game, and both go on alike.</summary>
    [Fact]
    public async Task ASaveAtTheDiscardQuestionReplaysToTheSameGame()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [War, "Island", "Hill Giant"], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var war = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == War);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(war.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(war));
        while (prompt.ChoiceView is null) prompt = await Answer(live, prompts, prompt, chapter: 1);
        prompt.PlayerId.Should().Be(live.Alice.Id);
        prompt.ChoiceView.Min.Should().Be(0);
        prompt.Candidates!.Select(c => c.InstanceId).Should()
            .BeEquivalentTo(live.Alice.Zones.Hand.CardsView.Select(c => c.InstanceId));

        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var discard = prompt.Candidates![0].InstanceId;
        var expected = await Discard(live, prompts, prompt);

        var replayed = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(save, Position,
            facade => facade.SubscribePrompts(p => replayed.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayed);
        while (replayed.Reader.TryRead(out var later)) restored = later;
        (await Discard(replay, replayed, restored)).Should().Be(expected);

        async Task<string> Discard(GameFacade facade, Channel<PromptDto> from, PromptDto p)
        {
            var next = await Answer(facade, from, p, new ChoiceCommand(p.ChoiceView!.Kind, [discard]));
            next = await Answer(facade, from, next, new ChoiceCommand(next.ChoiceView!.Kind, []));
            facade.Alice.Zones.Graveyard.CardsView.Select(c => c.InstanceId).Should().Contain(discard);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }

        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> from, PromptDto p,
            GameCommand? answer = null, int? chapter = null)
        {
            answer ??= chapter is { } start && p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true
                ? new ChooseModeCommand(start)
                : p.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(facade, p);
            await facade.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(from);
        }
    }
}
