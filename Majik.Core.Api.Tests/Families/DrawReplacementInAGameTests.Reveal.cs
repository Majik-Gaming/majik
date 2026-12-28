using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays each draw replacement in a game")]
[PlaysFamily(DrawReplacementFamily.FamilyName)]
public sealed partial class DrawReplacementInAGameTests
{
    private const string Chekov = "Pavel Chekov, First Posting";
    private static readonly WholeLineFamily RevealFamily = FamilyRegistry.LineFamily(DrawReplacementFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame { get; } = new CardLineGame(PlayPrintedRevealReplacement);

    public static bool Plays(CardEntity card, PrintedLine line) =>
        RevealFamily.Read(card, line) is { } reading && RevealFamily.Define(reading) is [var frame]
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    public static TheoryData<string> RevealReplacementCards() => RevealFamily.Cards();

    internal static async Task CastThenRevealForDraw(TestGame game, string name)
    {
        var owner = game.Alice;
        Assert.True(await game.CastAsync(owner, game.Place(owner, name, ZoneType.Hand)));
        await game.ResolveAsync();
        game.Script(owner).QueueMode(1);
        await CastDraw(game, owner, new EffectDef.Draw(QuantityDef.Of(1)));
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(RevealReplacementCards))]
    public async Task ThePrintedReplacementPlacesTheHitAndTheRemainder(string name)
    {
        var line = Assert.Single(RevealFamily.LinesOf(name));
        foreach (var seats in new[] { 2, 4 })
        {
            using var seating = Table.SeatAtLeast(seats);
            await PlayPrintedRevealReplacement(name, [line]);
        }
    }

    private static async Task PlayPrintedRevealReplacement(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New(deck: ["Grizzly Bears", "Hill Giant", "Forest", "Island", "Swamp"]);
        var owner = game.Alice;
        var deck = owner.Zones.Library.CardsView.ToArray();
        var source = game.Place(owner, name, ZoneType.Hand);
        game.AddMana(owner, "2GGU");
        Assert.True(await game.CastAsync(owner, source));
        await game.ResolveAsync();

        var chosenOrder = Assert.Single(lines).Parameters == "chosen-bottom";
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var log = Watch(game);
        game.Script(owner).QueueMode(1);
        if (chosenOrder)
            game.Script(owner).QueueChoice(offered => offered.Reverse().ToArray());

        await CastDraw(game, owner, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Equal(deck.Take(3), reveals.Select(e => e.Card));
        Assert.Same(deck[2], Assert.Single(owner.Zones.Hand.CardsView));
        Assert.Empty(draws);
        Assert.Equal(0, owner.CardsDrawnThisTurn);
        var remaining = owner.Zones.Library.CardsView;
        Assert.Equal(deck.Skip(3), remaining.Take(2));
        Assert.Equal(deck.Take(2).Select(card => card.InstanceId).Order(),
            remaining.Skip(2).Select(card => card.InstanceId).Order());
        Assert.All(game.Players, viewer => Assert.All(remaining, card =>
            Assert.False(SeatCardView.Of(viewer, card).MayKnowFace)));
        var orders = log.Entries.Where(e => e.Decision.Context.Reason == DecisionReason.ReorderLibrary);
        if (chosenOrder)
        {
            Assert.Same(owner, Assert.Single(orders).Decision.For);
            Assert.Equal(new[] { deck[1], deck[0] }, remaining.Skip(2));
        }
        else
        {
            Assert.Empty(orders);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChooseWhetherAndWhatToRevealInOneQuestionPerDraw(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Grizzly Bears", "Island"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
        AddRule(game, game.Alice, "Reveal instead",
            new EffectDef.RevealToMatch(RevealMatch.ChosenKind, RevealHitDestination.Hand, RevealRemainderDestination.RandomBottom),
            "Draw or reveal?");
        var log = Watch(game);
        var revealed = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueMode(0);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(3)));

        var questions = log.Entries.Where(e => e.Decision.Context.Reason is DecisionReason.May or DecisionReason.Modes);
        Assert.Collection(questions,
            first => Assert.Equal(3, Assert.IsType<ChooseOption>(first.Decision).Options.Count),
            second => Assert.Equal(3, Assert.IsType<ChooseOption>(second.Decision).Options.Count),
            third => Assert.Equal(3, Assert.IsType<ChooseOption>(third.Decision).Options.Count));
        Assert.Equal(new[] { "Forest", "Grizzly Bears" }, revealed.Select(e => e.Card.Name));
        Assert.Equal(new[] { "Forest", "Grizzly Bears", "Island" }, game.Alice.Zones.Hand.CardsView.Select(card => card.Name));
        Assert.Equal(1, Assert.Single(drawn).Ordinal);
        Assert.Equal(1, game.Alice.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task EmptyLibraryStillOffersBothKindsAndOnlyOrdinaryDrawLoses(int seats, bool replace)
    {
        using var game = NewGame(seats, cards: 0);
        game.Place(game.Alice, Chekov);
        var decisions = Watch(game);
        game.Script(game.Alice).QueueMode(replace ? 2 : 0);

        Assert.True(game.Services.Replacements.SavesFromEmptyLibrary(game.Alice));
        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Same(game.Alice, Assert.Single(RevealOffers(decisions)).Decision.For);
        Assert.Equal(!replace, game.Alice.HasLost);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task MaskDiscardsWhenBothDrawsAreReplaced(int seats, bool empty)
    {
        using var game = NewGame(seats, cards: empty ? 0 : 6);
        game.Place(game.Alice, Chekov);
        var mask = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Mask of Memory"));
        var attacker = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"));
        attacker.ClearSummoningSickness();
        mask.AttachTo(attacker);
        var discard = game.Place(game.Alice, "Island", ZoneType.Hand);
        var decisions = Watch(game);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        script.QueueYesNo(true);
        script.QueueMode(1);
        script.QueueMode(1);
        script.QueueMode(1);
        script.QueueChoice(_ => [discard]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, RevealOffers(decisions).Count());
        Assert.False(game.Alice.HasLost);
        Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
        Assert.Equal(ZoneType.Graveyard, discard.Zone);
    }

    private static IEnumerable<DecisionLogEntry> RevealOffers(DecisionLog decisions) =>
        decisions.Entries.Where(entry => entry.Decision is ChooseOption { Options.Count: 3 } choice
            && choice.Options[0] == "Draw a card");
}
