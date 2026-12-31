using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(AdditionalLandPlaySpellFamily))]
[PlaysFamily(AdditionalLandPlaySpellFamily.FamilyName)]
public sealed class AdditionalLandPlaySpellInAGameTests
{
    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(PlayPermission);

    private const string Explore = "Explore";

    private static AdditionalLandPlaySpellFamily Family => FamilyRegistry.Reader<AdditionalLandPlaySpellFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    private const string TargetExplores = "Target creature you control explores.";
    internal const string ExtraLand = "You may play an additional land this turn.";

    public static bool Plays(CardEntity card, PrintedLine line) =>
        PrintedLines.Of(card).Where(printed => printed.Number > 0).ToArray() is [var first, var second]
        && (first.Number == line.Number && FixedDraw.Read(second.RecordText) == 1
            || second.Number == line.Number && (first.RecordText == TargetExplores
                || TimedTopPlayObserver.Reads(first.Text)));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task AResolvedPermissionAddsOneLandPlayAndPutsTheLibraryCardInHand(string name) => PlayPermission(name);

    internal static async Task PlayPermission(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (PrintedLines.Of(row).Where(line => line.Number > 0).Select(line => line.Text).ToArray()
            is [var exile, ExtraLand] && TimedTopPlayObserver.Reads(exile))
        {
            await PlayAfterExile(name, row, exile);
            return;
        }

        using var game = new TestGame(new(Deck: ["Mountain", "Plains"]));
        var player = game.Alice;
        var normal = game.Place(player, "Forest", ZoneType.Hand);
        var extra = player.Zones.Library.CardsView[0];
        var refused = game.Place(player, "Island", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        var explores = game.Record<CreatureExploredEvent>();
        var drops = game.Services.LandDrops;
        var explorer = PrintedLines.Of(row).Any(line => line.RecordText == TargetExplores)
            ? game.Place(player, "Grizzly Bears") : null;
        var landPlaysAtExplore = -1;
        game.Services.EventBus.Subscribe<CreatureExploredEvent>(_ => landPlaysAtExplore = drops.MaxLandDropsThisTurn(player));

        (await Play(game, player, normal)).Should().BeTrue();
        (await Play(game, player, refused)).Should().BeFalse();
        var spell = explorer is null ? await ScenarioKit.Cast(game, player, name, "1G")
            : await ScenarioKit.Cast(game, player, name, "G", explorer);
        draws.Should().BeEmpty();
        drops.MaxLandDropsThisTurn(player).Should().Be(1);
        (await Play(game, player, refused)).Should().BeFalse();

        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        if (explorer is null) draws.Should().ContainSingle().Which.Card.Should().BeSameAs(extra);
        else
        {
            draws.Should().BeEmpty();
            explores.Should().ContainSingle().Which.Creature.Should().BeSameAs(explorer);
            extra.Zone.Should().Be(ZoneType.Hand);
            landPlaysAtExplore.Should().Be(1, "the additional land play is granted after exploring");
        }
        drops.DropsUsedThisTurn(player).Should().Be(1);
        (await Play(game, player, extra)).Should().BeTrue();
        (await Play(game, player, refused)).Should().BeFalse();
        drops.DropsUsedThisTurn(player).Should().Be(2);
        drops.MaxLandDropsThisTurn(game.Bob).Should().Be(1);
    }

    internal static async Task PlayAfterExile(string name, CardEntity row, string exile)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Memnite", "Memnite", "Memnite", "Memnite"]));
        var you = game.Alice;
        var first = game.Place(you, "Mountain", ZoneType.Hand);
        var second = game.Place(you, "Forest", ZoneType.Hand);
        var land = you.Zones.Library.CardsView[0];
        var allowanceDuringExile = new List<int>();
        var drops = game.Services.LandDrops;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
                allowanceDuringExile.Add(drops.MaxLandDropsThisTurn(you));
        });
        (await Play(game, you, first)).Should().BeTrue();
        (await Play(game, you, second)).Should().BeFalse();

        var check = new TimedTopPlayObserver(game, you, exile).Watch();
        await ScenarioKit.Cast(game, you, name, FaceCast.PoolMana(row.ManaCost!));
        await game.ResolveAsync();

        check(1);
        allowanceDuringExile.Should().NotBeEmpty().And.OnlyContain(allowance => allowance == 1);
        drops.MaxLandDropsThisTurn(you).Should().Be(2);
        (await Play(game, you, land)).Should().BeTrue();
        (await Play(game, you, second)).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCardIsAdmittedInCommander(int seats)
    {
        const string commander = "Eshki, Temur's Roar";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Explore], repository, seats).Should().BeEmpty();
        DeckListEntry[] list = [new(commander, 1, IsCommander: true), new(Explore, 1), new("Forest", 98)];
        DeckCheck.Problems(list, [], GameFormat.Commander, repository, seats).Should().BeEmpty();
    }

    [Fact]
    public async Task MultipleResolutionsAddToTheStaticPermissionAndResetOnTheNextTurn()
    {
        using var game = new TestGame(new(Deck: ["Mountain", "Forest", "Forest", "Forest"]),
            new(Deck: ["Island", "Island", "Island"]));
        var player = game.Alice;
        var dryad = game.Place(player, "Dryad of the Ilysian Grove");
        var lands = Enumerable.Range(0, 5).Select(_ => game.Place(player, "Wastes", ZoneType.Hand)).ToArray();

        for (var resolved = 0; resolved < 2; resolved++)
        {
            await ScenarioKit.Cast(game, player, Explore, "1G");
            await game.ResolveAsync();
        }

        var drops = game.Services.LandDrops;
        drops.MaxLandDropsThisTurn(player).Should().Be(3);
        drops.EffectiveMaxLandDropsThisTurn(player).Should().Be(4);
        foreach (var land in lands.Take(4)) (await Play(game, player, land)).Should().BeTrue();
        (await Play(game, player, lands[4])).Should().BeFalse();

        game.Leave(dryad, ZoneType.Graveyard);
        await game.RunTurnAsync(game.Bob, turn: 2);
        drops.MaxLandDropsThisTurn(player).Should().Be(1);
        drops.DropsUsedThisTurn(player).Should().Be(0);
        game.SetTurn(game.Bob, turn: 2);
        (await Play(game, player, lands[4])).Should().BeFalse();
        await game.RunTurnAsync(player, turn: 3);
        game.SetTurn(player, turn: 3);
        (await Play(game, player, lands[4])).Should().BeTrue();
        (await Play(game, player, player.Zones.Hand.CardsView.First())).Should().BeFalse();
    }

    [Fact]
    public async Task ADrawReplacementSeesTheGrantAlreadyInForce()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var player = game.Alice;
        var imp = game.Place(player, "Stinkweed Imp", ZoneType.Graveyard);
        game.Script(player).QueueYesNo(true);
        var offeredCaps = new List<int>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) =>
            {
                if (intent.Player == player) offeredCaps.Add(game.Services.LandDrops.MaxLandDropsThisTurn(player));
                return false;
            }, (intent, _) => intent, oneShot: false));
        var draws = game.Record<CardDrawnEvent>();

        await ScenarioKit.Cast(game, player, Explore, "1G");
        await game.ResolveAsync();

        offeredCaps.Should().NotBeEmpty().And.OnlyContain(cap => cap == 2);
        draws.Should().BeEmpty();
        player.Zones.Hand.CardsView.Should().ContainSingle().Which.Should().BeSameAs(imp);
        player.Zones.Library.Count.Should().Be(ScenarioKit.Library.Length - 5);
        (await Play(game, player, game.Place(player, "Forest", ZoneType.Hand))).Should().BeTrue();
        (await Play(game, player, game.Place(player, "Forest", ZoneType.Hand))).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachCopyGrantsAndDrawsForItsControllerWithoutChangingWhenLandsAreLegal(bool ownCopy)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
            new(Deck: ScenarioKit.Library));
        var third = game.Players[2];
        var copier = ownCopy ? game.Alice : third;
        var opposingLand = game.Place(third, "Forest", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.CastAndCopy(game, game.Alice, copier, Explore, "1G");

        draws.Select(draw => draw.Player).Should().Equal(copier, game.Alice);
        game.Services.LandDrops.MaxLandDropsThisTurn(game.Alice).Should().Be(ownCopy ? 3 : 2);
        game.Services.LandDrops.MaxLandDropsThisTurn(game.Bob).Should().Be(1);
        game.Services.LandDrops.MaxLandDropsThisTurn(third).Should().Be(ownCopy ? 1 : 2);
        (await Play(game, third, opposingLand)).Should().BeFalse();

        var fork = Fork(game.Game);
        var forkThird = fork.State.PlayerFor(third);
        using (fork.Driver.Open())
        {
            fork.LandDrops.MaxLandDropsThisTurn(forkThird).Should().Be(ownCopy ? 1 : 2);
            (await fork.Driver.ActAsync(forkThird, new PriorityAction.PlayLand(fork.State.CardMap[opposingLand.InstanceId])))
                .Should().BeFalse();
        }
    }

    [Fact]
    public async Task AWaitingSpellAndAnAlreadyGrantedLandPlaySurviveIndependentForks()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var normal = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var extra = game.Place(game.Alice, "Island", ZoneType.Hand);
        var spare = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        (await Play(game, game.Alice, normal)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Alice, Explore, "1G");
        var waiting = Fork(game.Game);
        foreach (var copy in new[] { Fork(waiting.Game), waiting })
        {
            var player = copy.Game.Players[0];
            using var run = copy.Driver.Open();
            copy.LandDrops.MaxLandDropsThisTurn(player).Should().Be(1);
            (await PlayIn(copy, player, extra)).Should().BeFalse();
            await copy.Driver.PriorityRoundAsync();
            copy.LandDrops.MaxLandDropsThisTurn(player).Should().Be(2);
            await UseRemainingPlay(copy, player);
        }
        game.Services.LandDrops.MaxLandDropsThisTurn(game.Alice).Should().Be(1);
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(1);
        game.Services.Stack.Count.Should().Be(1);
        extra.Zone.Should().Be(ZoneType.Hand);

        await game.ResolveAsync();
        var granted = Fork(game.Game);
        var nested = Fork(granted.Game);
        var nestedPlayer = nested.Game.Players[0];
        using (nested.Driver.Open())
        {
            nested.LandDrops.MaxLandDropsThisTurn(nestedPlayer).Should().Be(2);
            nested.Driver.BeginStep(StepStateType.BeginningOfCombat);
            (await PlayIn(nested, nestedPlayer, extra)).Should().BeFalse();
            nested.Driver.BeginStep(StepStateType.PostCombatMain);
            await UseRemainingPlay(nested, nestedPlayer);
        }
        await nested.ResumeAsync(PhaseStateType.TurnEnding, nestedPlayer, turnNumber: 1, maxTurns: 1);
        nested.LandDrops.MaxLandDropsThisTurn(nestedPlayer).Should().Be(1);
        nested.LandDrops.DropsUsedThisTurn(nestedPlayer).Should().Be(2);
        var afterCleanup = Fork(nested.Game);
        afterCleanup.LandDrops.MaxLandDropsThisTurn(afterCleanup.Game.Players[0]).Should().Be(1);
        afterCleanup.LandDrops.DropsUsedThisTurn(afterCleanup.Game.Players[0]).Should().Be(2);

        granted.LandDrops.MaxLandDropsThisTurn(granted.Game.Players[0]).Should().Be(2);
        granted.LandDrops.DropsUsedThisTurn(granted.Game.Players[0]).Should().Be(1);
        game.Services.LandDrops.MaxLandDropsThisTurn(game.Alice).Should().Be(2);
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(1);

        var seeded = Fork(granted.Game, new Dictionary<Guid, int> { [game.Alice.Id] = 0 });
        seeded.LandDrops.MaxLandDropsThisTurn(seeded.Game.Players[0]).Should().Be(2);
        seeded.LandDrops.DropsUsedThisTurn(seeded.Game.Players[0]).Should().Be(0);

        async Task UseRemainingPlay(SandboxGame copy, Player player)
        {
            copy.LandDrops.DropsUsedThisTurn(player).Should().Be(1);
            (await PlayIn(copy, player, extra)).Should().BeTrue();
            (await PlayIn(copy, player, spare)).Should().BeFalse("the fork already used both land plays");
            copy.LandDrops.DropsUsedThisTurn(player).Should().Be(2);
        }

        static Task<bool> PlayIn(SandboxGame copy, Player player, ICard land) =>
            copy.Driver.ActAsync(player, new PriorityAction.PlayLand(copy.State.CardMap[land.InstanceId]));
    }

    [Fact]
    public async Task SavedPriorityReplaysTheGrantAndOnlyTheRemainingLandPlay()
    {
        var table = Position();
        using var live = table.Facade;
        var green = table.In(table.Alice, ZoneType.Hand, "Forest");
        var extra = table.In(table.Alice, ZoneType.Hand, "Island");
        var spare = table.In(table.Alice, ZoneType.Hand, "Mountain");
        var explore = table.In(table.Alice, ZoneType.Hand, Explore);
        GameSnapshot? announced = null, granted = null;

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            if (explore.Zone == ZoneType.Stack)
            {
                Assert.Empty(legal.PlayableLandIds);
                announced ??= live.SaveSnapshot();
                return null;
            }
            if (green.Zone == ZoneType.Hand && legal.PlayableLandIds.Contains(green.InstanceId))
                return new PlayLandCommand(green.InstanceId);
            if (explore.Zone == ZoneType.Hand && legal.CastableCardIds.Contains(explore.InstanceId))
                return LiveTable.Cast(explore);
            if (extra.Zone == ZoneType.Hand && legal.PlayableLandIds.Contains(extra.InstanceId))
            {
                granted ??= live.SaveSnapshot();
                Assert.Contains(spare.InstanceId, legal.PlayableLandIds);
                return new PlayLandCommand(extra.InstanceId);
            }
            Assert.DoesNotContain(spare.InstanceId, legal.PlayableLandIds);
            return null;
        });
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, extra.Zone);
        Assert.DoesNotContain(spare, live.Alice.Zones.Battlefield.CardsView);
        Assert.Equal(1, live.LandDrops.MaxLandDropsThisTurn(live.Alice));
        Assert.Equal(2, live.LandDrops.DropsUsedThisTurn(live.Alice));

        foreach (var save in new[] { Assert.IsType<GameSnapshot>(announced), Assert.IsType<GameSnapshot>(granted) })
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            var input = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
            using var replay = await GameFacade.FromSnapshot(input, () => Position().Facade,
                host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var prompt = await Next();
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            Assert.Equal(1, replay.LandDrops.DropsUsedThisTurn(replay.Alice));
            while (!replay.LiveStack.IsEmpty || prompt.PlayerId != replay.Alice.Id)
                prompt = await Answer(new PassPriorityCommand());
            Assert.Equal(2, replay.LandDrops.MaxLandDropsThisTurn(replay.Alice));

            var replayedExtra = Assert.Single(replay.Alice.Zones.Hand.CardsView, card => card.Name == "Island");
            var replayedSpare = Assert.Single(replay.Alice.Zones.Hand.CardsView, card => card.Name == "Mountain");
            Assert.Contains(replayedExtra.InstanceId, prompt.LegalActions!.PlayableLandIds);
            Assert.Contains(replayedSpare.InstanceId, prompt.LegalActions.PlayableLandIds);
            prompt = await Answer(new PlayLandCommand(replayedExtra.InstanceId));
            Assert.Equal(replay.Alice.Id, prompt.PlayerId);
            Assert.Empty(prompt.LegalActions!.PlayableLandIds);
            Assert.Equal(ZoneType.Battlefield, replayedExtra.Zone);
            Assert.Equal(ZoneType.Hand, replayedSpare.Zone);
            Assert.Equal(2, replay.LandDrops.DropsUsedThisTurn(replay.Alice));

            Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            async Task<PromptDto> Answer(GameCommand command)
            {
                await replay.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                return await Next();
            }
        }

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: ["Forest", "Island", "Mountain", Explore],
                Battlefield: ["Forest", "Wastes"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }
    }

    private static Task<bool> Play(TestGame game, Player player, ICard land) =>
        game.ActAsync(player, new PriorityAction.PlayLand(land));

    private static SandboxGame Fork(Majik.Core.Game.Game game, IReadOnlyDictionary<Guid, int>? used = null) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared, used);
}
