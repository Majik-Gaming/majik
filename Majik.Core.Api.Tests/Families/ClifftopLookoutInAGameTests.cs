using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ClifftopLookoutInAGameTests
{
    internal const string Lookout = "Clifftop Lookout";
    internal const string ChoiceLand = "Sunken Citadel";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = EntryRevealFirstLandPartition.Name;
    private static readonly string[] KnownPrefix = ["Grizzly Bears", "Hill Giant", "Lightning Bolt", "Forest", "Island", "Plains"];

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingRevealsThroughTheFirstLand(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) => Baseline(game, frame);

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyEntry(game, table.You, () => TriggeredLineProofTests.Entry(game, table, card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("~ enters", "~ attacks", StringComparison.Ordinal);
            yield return line.Replace("a land card", "a creature card", StringComparison.Ordinal);
            yield return line.Replace("battlefield tapped", "battlefield", StringComparison.Ordinal);
            yield return line.Replace("bottom of your library", "top of your library", StringComparison.Ordinal);
            yield return line.Replace("a random order", "any order", StringComparison.Ordinal);
            yield return line.Replace("in a random order.", "in a random order. Draw a card.", StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task TheDeckBuiltCardRevealsThroughTheFirstLandAndBottomsOnlyTheOtherReveals(int seats, int seed)
    {
        Assert.Empty(CardPlayability.RefusedIn([Lookout], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: [Lookout, .. KnownPrefix]);
        using var game = new TestGame(alice: seats == 2 ? deck : null, carol: seats == 4 ? new() : null,
            dave: seats == 4 ? deck : null, playersGame: true);
        var you = seats == 4 ? game.Players[^1] : game.Alice;
        game.SetTurn(you);
        var library = you.Zones.Library;
        var source = (Permanent)library.CardsView.Single(card => card.Name == Lookout);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        var order = library.CardsView.ToArray();
        var reveals = PublicReveals(game, you, order[4..]);
        var entered = new List<(ICard Card, bool Tapped)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield)
                entered.Add((move.Card, ((Permanent)move.Card).IsTapped));
        });
        GameRandomRegistry.Set(you, new GameRandom(seed));
        game.AddMana(you, "2G");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();

        Assert.True(you.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal((1, 2), StaticBonusProof.Stats(source));
        Assert.True(source.HasEffectiveKeyword("Reach"));
        Assert.Equal(order[..4], reveals);
        Assert.Equal([(order[3], true)], entered);
        Assert.Equal(ExpectedOrder(order, seed), library.CardsView);
        Assert.All(library.CardsView, card => Assert.All(game.Players, player => Assert.False(HiddenZoneReveals.GrantsSight(card, player))));
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(you));
        Assert.Empty(game.Script(you).LibraryPicksSeen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInstructionWithNoLandRevealsEverythingAndKeepsTheCardsInTheLibrary(bool empty)
    {
        using var game = new TestGame(empty ? null : new(Deck: KnownPrefix[..3]));
        var order = game.Alice.Zones.Library.CardsView.ToArray();
        var originalObjects = order.Cast<Card>().Select(card => card.Ref).ToHashSet();
        var reveals = PublicReveals(game, game.Alice, []);
        GameRandomRegistry.Set(game.Alice, new GameRandom(1));
        game.Enter(game.Alice, Lookout);
        await game.ResolveAsync();

        Assert.Equal(order, reveals);
        Assert.Equal<ICard>(empty ? [] : [order[1], order[2], order[0]], game.Alice.Zones.Library.CardsView);
        // CR 701.20d. The same physical cards are in the library as new objects.
        Assert.All(originalObjects, reference => Assert.Null(game.Game.TryGet(reference)));
        Assert.All(order, card => Assert.Equal(ZoneType.Library, card.Zone));
        Assert.False(game.Alice.HasLost);
        Assert.Empty(game.Script(game.Alice).LibraryPicksSeen);
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var builder = CardDefinition.Creature("Fixture Scout", "", 1, 2);
        if (frame is not null) builder.WithAbility(frame);
        var source = (Card)DefinitionBuild.Build(builder.Build(), game.Alice);
        return VerifyEntry(game, game.Alice, () => game.Enter(game.Alice, source));
    }

    internal static async Task VerifyEntry(TestGame game, Player controller, Action enter)
    {
        var order = PrepareLibrary(game, controller);
        var reveals = PublicReveals(game, controller, order[4..]);
        GameRandomRegistry.Set(controller, new GameRandom(1));
        enter();
        await game.ResolveAsync();

        Assert.Equal(order[..4], reveals);
        Assert.Same(controller, order[3].Controller);
        Assert.Equal(ZoneType.Battlefield, order[3].Zone);
        Assert.True(((Permanent)order[3]).IsTapped);
        Assert.Equal(ExpectedOrder(order, 1), controller.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatsFiringUsesItsOwnLibraryAfterItsSourceChangesControl(bool leaves)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), new(Deck: ["Swamp"]), carol: new(Deck: KnownPrefix));
        var source = (Permanent)game.Place(game.Alice, Lookout, ZoneType.Hand);
        var order = game.Carol.Zones.Library.CardsView.ToArray();
        var reveals = PublicReveals(game, game.Carol, order[4..]);
        GameRandomRegistry.Set(game.Carol, new GameRandom(1));
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Carol);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        if (leaves) ScenarioKit.Leave(game, source);
        await game.ResolveAsync();

        Assert.Equal(order[..4], reveals);
        Assert.Equal(ExpectedOrder(order, 1), game.Carol.Zones.Library.CardsView);
        Assert.Same(game.Carol, order[3].Controller);
        Assert.True(((Permanent)order[3]).IsTapped);
        Assert.Equal("Mountain", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
        Assert.Equal("Swamp", Assert.Single(game.Bob.Zones.Library.CardsView).Name);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyRevealsItsNewControllersLibrary()
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain"]), carol: new());
        var original = (Permanent)game.Place(game.Alice, Lookout);
        await VerifyEntry(game, game.Carol, () =>
            Assert.Single(TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones)));
        Assert.Equal("Mountain", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheLandAwaitsItsEntryChoiceWhileTheRevealedPrefixIsPublic()
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", ChoiceLand, "Forest"]), carol: new());
        var order = game.Alice.Zones.Library.CardsView.ToArray();
        var land = (Permanent)order[1];
        var prompts = 0;
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            prompts++;
            Assert.Contains(ManaColor.Blue, candidates.OfType<ManaColor>());
            Assert.Equal(ZoneType.Library, land.Zone);
            Assert.True(HiddenZoneReveals.GrantsSight(order[0], game.Carol));
            Assert.True(HiddenZoneReveals.GrantsSight(land, game.Carol));
            Assert.False(HiddenZoneReveals.GrantsSight(order[2], game.Carol));
            return [ManaColor.Blue];
        });
        game.Enter(game.Alice, Lookout);
        await game.ResolveAsync();

        Assert.Equal(1, prompts);
        Assert.Equal(ManaColor.Blue, ColorChoice.Of(land)!.Chosen);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.True(land.IsTapped);
        Assert.Equal<ICard>([order[2], order[0]], game.Alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacedLandMoveNeverUsesTheNextLandOrAddsTheChosenLandToTheBottomPile(bool stays)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Forest", "Island"]));
        var order = game.Alice.Zones.Library.CardsView.ToArray();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == order[1] && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield,
            (move, _) => stays ? null : move with { ToZone = ZoneType.Exile }));
        game.Enter(game.Alice, Lookout);
        await game.ResolveAsync();

        Assert.Equal(stays ? ZoneType.Library : ZoneType.Exile, order[1].Zone);
        Assert.Equal<ICard>(stays ? [order[1], order[2], order[0]] : [order[2], order[0]], game.Alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AWaitingOrStackedFiringAfterItsSourceLeavesRevealsTheForksOwnCards(bool stacked, bool supplied)
    {
        using var game = new TestGame(carol: new(Deck: KnownPrefix));
        var order = game.Carol.Zones.Library.CardsView.ToArray();
        var source = (Permanent)game.Enter(game.Carol, Lookout);
        if (stacked)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        var sourceObject = source.Ref;
        ScenarioKit.Leave(game, source);
        GameRandomRegistry.Set(game.Carol, new GameRandom(1));
        var parent = Fork(game.Game, supplied);
        var child = Fork(parent.Game, supplied);
        foreach (var fork in new[] { child, parent })
        {
            Assert.True(fork.State.IsComplete);
            var controller = fork.Game.Players.Single(player => player.Id == game.Carol.Id);
            var firing = Assert.IsType<TriggeredAbility>(stacked ? fork.Game.Services.Stack.Top
                : Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(sourceObject, firing.SourceObject);
            Assert.Same(controller, firing.Controller);
            var ownOrder = controller.Zones.Library.CardsView.ToArray();
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Battlefield, ownOrder[3].Zone);
            Assert.True(((Permanent)ownOrder[3]).IsTapped);
            Assert.Equal(ExpectedOrder(ownOrder, 1), controller.Zones.Library.CardsView);
            Assert.Equal(order, game.Carol.Zones.Library.CardsView);
        }
        await game.ResolveAsync();
        Assert.Equal(ExpectedOrder(order, 1), game.Carol.Zones.Library.CardsView);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game, bool includeStack) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            includeStack ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static ICard[] PrepareLibrary(TestGame game, Player player)
    {
        var library = player.Zones.Library;
        for (var i = 0; i < KnownPrefix.Length; i++)
        {
            var added = game.Place(player, KnownPrefix[i], ZoneType.Library);
            library.RemoveCard(added);
            library.InsertCardAt(i, added);
        }
        return library.CardsView.ToArray();
    }

    private static ICard[] ExpectedOrder(ICard[] before, int seed) => seed == 1
        ? [.. before[4..], before[1], before[2], before[0]]
        : [.. before[4..], before[1], before[0], before[2]];

    private static List<ICard> PublicReveals(TestGame game, Player player, IReadOnlyList<ICard> unshown)
    {
        var cards = new List<ICard>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(reveal =>
        {
            Assert.Same(player, reveal.Player);
            Assert.Equal(ZoneType.Library, reveal.From);
            Assert.Null(reveal.Viewers);
            Assert.All(game.Players, viewer =>
            {
                Assert.True(HiddenZoneReveals.GrantsSight(reveal.Card, viewer));
                Assert.All(unshown, card => Assert.False(HiddenZoneReveals.GrantsSight(card, viewer)));
            });
            cards.Add(reveal.Card);
        });
        return cards;
    }
}
