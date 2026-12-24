using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Discard, mill, scry, surveil and token creation as steps of one instruction: each step is done in full before the
/// next (CR 608.2c), on what the earlier step left (CR 701.9, 701.17, 701.22, 701.25, 701.7).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SequenceStepsInAGameTests
{
    private static TestGame NewGame(int seats = 2, int deck = 10)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", deck)]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task<Card> CastWords(TestGame game, string words)
    {
        var card = OrderedStepsSpellTimingTests.Built(game, words);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        return card;
    }

    private static IReadOnlyList<ICard> Library(Player player) => [.. player.Zones.Library.GetCards()];

    private static IReadOnlyList<ICard> Hand(Player player) => [.. player.Zones.Hand.GetCards()];

    // CR 608.2c, 701.9a: after a draw the drawn card may be the one discarded; a card drawn after the discard may not.
    [Theory]
    [InlineData("draw a card, then discard a card", true)]
    [InlineData("discard a card, then draw a card", false)]
    public async Task TheDiscardChoosesAmongTheCardsHeldWhenItHappens(string words, bool drawnIsOffered)
    {
        using var game = NewGame();
        var held = game.Place(game.Alice, "Island", ZoneType.Hand);
        var other = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var top = Library(game.Alice)[0];
        IReadOnlyList<ICard> offered = [];
        game.Script(game.Alice).QueueFromHand(cards => { offered = [.. cards]; return held; });
        await CastWords(game, words);
        await game.ResolveAsync();

        offered.Contains(top).Should().Be(drawnIsOffered);
        offered.Should().Contain([held, other]);
        held.Zone.Should().Be(ZoneType.Graveyard);
        top.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 609.3: with nothing to discard the step does nothing and asks nothing, and the next one is still done.
    [Fact]
    public async Task WithAnEmptyHandAndLibrary_NothingIsAsked_AndTheDrawStillHappens()
    {
        using var game = NewGame(deck: 0);
        var asked = 0;
        game.Script(game.Alice).QueueFromHand(cards => { asked++; return cards.FirstOrDefault(); });
        var discarded = game.Record<DiscardedEvent>();
        await CastWords(game, "discard a card, then draw a card");
        await game.ResolveAsync();

        asked.Should().Be(0);
        discarded.Should().BeEmpty();
        game.Alice.HasLost.Should().BeTrue("the draw was still tried (CR 704.5b)");
    }

    // CR 609.3, 701.9b: fewer cards than asked are all discarded.
    [Fact]
    public async Task WithFewerCardsThanAsked_AllAreDiscarded_AndTheNextStepIsDone()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();
        await CastWords(game, "discard two cards, then draw a card");
        await game.ResolveAsync();

        discarded.Should().ContainSingle();
        Hand(game.Alice).Should().ContainSingle();
    }

    // CR 702.35a, 614.6: a discard that goes to another zone is a discard, and the later step happens.
    [Theory]
    [InlineData("Leyline of the Void")]
    [InlineData("Fiery Temper")]
    public async Task ADiscardSentElsewhere_StillLetsTheNextStepHappen(string which)
    {
        using var game = NewGame();
        var held = which == "Fiery Temper"
            ? game.Place(game.Alice, "Fiery Temper", ZoneType.Hand) : game.Place(game.Alice, "Island", ZoneType.Hand);
        if (which != "Fiery Temper") game.Place(game.Bob, "Leyline of the Void");
        game.Script(game.Alice).QueueFromHand(held);
        game.Script(game.Alice).QueueYesNo(false);
        var drawn = Library(game.Alice)[0];
        await CastWords(game, "discard a card, then draw a card");
        await game.ResolveAsync();

        drawn.Zone.Should().Be(ZoneType.Hand);
        held.Zone.Should().NotBe(ZoneType.Hand);
        if (which != "Fiery Temper") held.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 614.16: a token doubler applies to the creation alone. CR 121.2, 614.11: a draw replaced or stopped applies to the draw.
    [Theory]
    [InlineData("Anointed Procession", 2, 4)]
    [InlineData("Spirit of the Labyrinth", 1, 2)]
    public async Task AReplacementAppliesToItsOwnStep(string replacement, int draws, int treasures)
    {
        using var game = NewGame();
        game.Place(replacement == "Spirit of the Labyrinth" ? game.Bob : game.Alice, replacement);
        var held = Hand(game.Alice).Count;
        await CastWords(game, "draw two cards and create two Treasure tokens");
        await game.ResolveAsync();

        Hand(game.Alice).Should().HaveCount(held + draws);
        game.Alice.Zones.Battlefield.GetCards().Count(p => p.Name.StartsWith("Treasure", StringComparison.Ordinal)).Should().Be(treasures);
    }

    // CR 701.22a: the card kept on top is the one drawn, and only the player who scries sees the cards.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardKeptOnTop_IsTheOneDrawn_AndNoOtherSeatSeesIt(int seats)
    {
        using var game = NewGame(seats);
        var cards = Library(game.Alice).Take(2).ToArray();
        game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision([cards[0]], [cards[1]]));
        var revealed = game.Record<CardRevealedEvent>();
        await CastWords(game, "scry 2, then draw a card");
        await game.ResolveAsync();

        cards[1].Zone.Should().Be(ZoneType.Hand);
        Library(game.Alice)[^1].Should().BeSameAs(cards[0]);
        revealed.Should().HaveCount(2).And.OnlyContain(e => e.Viewers!.Single() == game.Alice);
    }

    // CR 701.25a: a card surveilled into the graveyard is not the one drawn.
    [Fact]
    public async Task ASurveilledCardInTheGraveyard_IsNotDrawn()
    {
        using var game = NewGame();
        var cards = Library(game.Alice).Take(2).ToArray();
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([cards[0]], [cards[1]]));
        await CastWords(game, "surveil 2, then draw a card");
        await game.ResolveAsync();

        cards[0].Zone.Should().Be(ZoneType.Graveyard);
        cards[1].Zone.Should().Be(ZoneType.Hand);
    }

    // CR 701.17b, 704.5b: milling more than are left mills them all and loses nobody the game.
    [Fact]
    public async Task MillingMoreThanAreLeft_MillsThemAll_AndLosesNothing()
    {
        using var game = NewGame(deck: 1);
        var only = Library(game.Alice)[0];
        await CastWords(game, "you gain 1 life and mill three cards");
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        only.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.HasLost.Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(21);
    }

    // CR 707.10, 109.5: a copy's "you" is the copy's controller, who makes each choice.
    [Fact]
    public async Task ACopy_AsksItsOwnControllerToDiscard()
    {
        using var game = NewGame();
        var mine = game.Place(game.Alice, "Island", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(mine);
        game.Script(game.Bob).QueueFromHand(theirs);
        await CastWords(game, "draw a card, then discard a card");
        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copier, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.Zone.Should().Be(ZoneType.Graveyard);
        Library(game.Bob).Should().HaveCount(9);
    }

    // CR 704.3, 704.5b: a player who tries to draw from an empty library in the middle still does the next step, then loses.
    [Fact]
    public async Task ADrawFromAnEmptyLibraryInTheMiddle_LosesOnlyAfterTheNextStep()
    {
        using var game = NewGame(deck: 0);
        var held = game.Place(game.Alice, "Island", ZoneType.Hand);
        await CastWords(game, "draw a card, then discard a card");
        await game.ResolveAsync();

        held.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.HasLost.Should().BeTrue();
    }
}
