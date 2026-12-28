using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HistoricInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RemovingTheGrantAfterBlocksDoesNotUndoTheBlock(int seats)
    {
        using var game = Seats(seats);
        var source = game.Place(game.Alice, Giants);
        var attacker = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var blocker = (Permanent)game.Place(game.Bob, "Giant Spider");
        var removal = game.Place(game.Alice, "Disenchant", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([source]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            attacker.HasEffectiveKeyword("Flying").Should().BeTrue();
            game.AddMana(game.Alice, "1W");
            return new PriorityAction.CastSpell(removal, [source]);
        });

        var combat = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (blocker, attacker));
        combat.Refused.Should().BeEmpty();
        combat.Blocked(blocker, attacker).Should().BeTrue();
        combat.DealtBy(attacker, game.Bob).Should().Be(0);
        combat.DealtBy(attacker, blocker).Should().Be(2);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAttackWhenTheHistoricCreatureCanFlyOverTheBlocker(bool clientBot)
    {
        using var game = Seats(2);
        var (you, foe) = (game.Alice, game.Bob);
        var attacker = (Permanent)game.Place(you, "Isamaru, Hound of Konda");
        game.Place(foe, "Hill Giant");
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(you);
        var request = new AttackRequest(you, [attacker], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);
        var context = game.Context(you).Declaring(request);
        (await bot.DeclareAttackersAsync(context, request.Eligible)).Attackers.Should().BeEmpty();

        game.Place(you, Giants);
        var before = Fingerprint(game);
        var plan = await bot.DeclareAttackersAsync(context, request.Eligible);
        request.Check(plan).Should().BeNull();
        plan.Attackers.Should().ContainSingle().Which.Attacker.Should().BeSameAs(attacker);
        Fingerprint(game).Should().Be(before);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkResolvesTheGrantAndCanRemoveItIndependently(int seats)
    {
        using var game = Seats(seats);
        var creature = (Permanent)game.Place(game.Alice, "Steel Overseer");
        var source = await ScenarioKit.Cast(game, game.Alice, Giants, "2U");
        var fork = SandboxGame.From(game.Players, new GameRandom(42), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.StackCopyIssues.Should().BeEmpty();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var copy = (Permanent)fork.State.CardMap[creature.InstanceId];
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        creature.HasEffectiveKeyword("Flying").Should().BeFalse();

        var copiedSource = (Permanent)fork.State.CardMap[source.InstanceId];
        fork.Game.Services.Effects.Register(AbilityEffects.LoseAll(copiedSource));
        await game.ResolveAsync();
        copy.HasEffectiveKeyword("Flying").Should().BeFalse();
        creature.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFacadeSnapshotReplaysFlyingAndTheSameBoard(int seats)
    {
        const int seed = 352972;
        const string HistoricCreature = "Steel Overseer";
        var moves = new List<(string Card, ZoneType From, ZoneType To)>();
        var replayMoves = new List<(string Card, ZoneType From, ZoneType To)>();

        GameFacade Table(List<(string Card, ZoneType From, ZoneType To)> observed)
        {
            var alice = new Seat(Hand: [Giants], Battlefield: [HistoricCreature, "Island", "Island", "Island"]);
            var other = new Seat(Battlefield: [HistoricCreature]);
            var game = seats == 4
                ? LiveTable.Create(alice, other, other, other).Facade
                : LiveTable.Create(alice, other).Facade;
            game.EventBus.Subscribe<CardMovedEvent>(move => observed.Add((move.Card.Name, move.FromZone, move.ToZone)));
            return game;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table(moves);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == Giants);
        var creature = (Permanent)live.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == HistoricCreature);
        var question = await Next();
        while (!creature.HasEffectiveKeyword("Flying"))
        {
            var command = question.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true ? LiveTable.Cast(source)
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            await live.SubmitAsync(command with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
            question = await Next();
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Table(replayMoves)).WaitAsync(HangGuard.Bound);
        moves.Should().Contain((Giants, ZoneType.Stack, ZoneType.Battlefield));
        replayMoves.Should().Equal(moves);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        var copied = (Permanent)replay.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == HistoricCreature);
        copied.HasEffectiveKeyword("Flying").Should().BeTrue();

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void ABoardPassGrantsFlyingOnceToEachMatchingPermanent(int candidates)
    {
        using var game = Seats(2);
        game.Place(game.Alice, Giants);
        var creatures = Enumerable.Range(0, candidates).Select(i => (Permanent)game.Place(game.Alice,
            i % 2 == 0 ? "Steel Overseer" : "Grizzly Bears")).ToArray();
        var before = Fingerprint(game);
        var grants = 0;
        foreach (var creature in creatures)
        {
            var count = game.Services.Effects.CountKeywordInstances(creature, "Flying");
            count.Should().Be(creature.HasType(Majik.Core.Cards.Types.CardType.Artifact) ? 1 : 0);
            grants += count;
        }
        grants.Should().Be((candidates + 1) / 2);
        Fingerprint(game).Should().Be(before);
    }

    [Fact]
    public async Task AWatchedHistoricEntryUsesTheEntrantAndItsController()
    {
        using var game = Seats(4);
        var entrant = PermanentPhrase.Read("another nontoken historic permanent you control")!.Value;
        var definition = CardDefinition.Enchantment("Fixture Entry Watch", "{2}")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectEnters(entrant.Whose, entrant.What, entrant.Another),
                new EffectDef.Draw(QuantityDef.Of(1)))).Build();
        game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        await game.EnterAsync(game.Bob, "Steel Overseer");
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        game.Alice.Zones.Hand.CardsView.Should().BeEmpty();

        await game.EnterAsync(game.Alice, "Steel Overseer");
        await game.ResolveAsync();
        game.Alice.Zones.Hand.CardsView.Should().ContainSingle();
    }

    [Fact]
    public async Task AControllerCanConcedeWhileGuardiansIsChoosingATarget()
    {
        const string Name = "Guardians of Koilos";
        const string Target = "Steel Overseer";
        var table = LiveTable.Create(new Seat(Hand: [Name], Battlefield: [Target, .. Enumerable.Repeat("Island", 5)]),
            new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Name);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Alice.Id
                || !prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            concession = live.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));
        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        live.LiveStack.GetAll().Should().BeEmpty();
        live.Alice.Zones.Hand.CardsView.Should().NotContain(card => card.Name == Target);
    }
    private static string Fingerprint(TestGame game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
}
