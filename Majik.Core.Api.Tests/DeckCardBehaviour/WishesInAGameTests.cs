using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4372 — CR 400.11b, 701.20: the wishes (a card you own from outside the game) in a real game, deck-built:
/// the sideboard is the "outside the game" source, the eligible cards match the card's filter, and the pick
/// is the person's. Karn, the Great Creator's -2 also reaches face-up exile (EldraziTronKarnInAGameTests).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class WishesInAGameTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static void Sideboard(LiveTable t, params string[] names) =>
        t.Facade.PopulateSideboard(t.Alice, names.Select(n => DeckCardShellBuilder.Build(Repo.GetByName(n)!)).ToList());

    [Fact]
    public async Task GlitteringWish_PutsAMulticoloredCardFromTheSideboardIntoTheHand_AndExilesItself()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Glittering Wish"], Battlefield: ["Forest", "Plains"]), new Seat());
        Sideboard(t, "Dismember", "Lightning Helix");
        var wish = t.In(t.Alice, ZoneType.Hand, "Glittering Wish");
        var helix = t.In(t.Alice, ZoneType.Sideboard, "Lightning Helix");
        var dismember = t.In(t.Alice, ZoneType.Sideboard, "Dismember");
        await t.RunAsync(t.InMain(() => LiveTable.Cast(wish)));
        t.Problems.Should().BeEmpty();
        helix.Zone.Should().Be(ZoneType.Hand, "a multicolored card you own from outside the game");
        dismember.Zone.Should().Be(ZoneType.Sideboard, "a mono-colored card is not eligible");
        wish.Zone.Should().Be(ZoneType.Exile, "\"Exile Glittering Wish\"");
    }

    // CR 903.11 — no card is brought into a Commander game from outside the game by an effect that doesn't
    // say it does so in Commander.
    [Theory]
    [InlineData("Burning Wish", "{R}{R}", "Pyroclasm")]
    [InlineData("Cunning Wish", "{U}{U}{U}", "Counterspell")]
    [InlineData("Death Wish", "{B}{B}{B}", "Counterspell")]
    [InlineData("Living Wish", "{G}{G}", "Forest")]
    public async Task InACommanderGame_AWishFindsNothingOutsideTheGame(string name, string mana, string outside)
    {
        using var game = new TestGame(
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"], Sideboard: [outside]),
            bob: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander);
        var wish = game.Place(game.Alice, name, ZoneType.Hand);
        var card = game.Alice.Zones.Sideboard.GetCards().Single();
        var life = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Sideboard);
        wish.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(name == "Death Wish" ? life - (life + 1) / 2 : life);
    }

    // CR 109.5, 707.10 — "you" on a copy is the copy's controller, for the pick and for the life.
    [Fact]
    public async Task ACopyOfDeathWish_TakesFromItsControllersSideboard_AndCostsThatPlayerHalfTheirLife()
    {
        using var game = new TestGame(
            alice: new TestSeat(Sideboard: ["Lightning Bolt"]), bob: new TestSeat(Sideboard: ["Counterspell"]));
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);
        var reverberate = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        var alices = game.Alice.Zones.Sideboard.GetCards().Single();
        var bobs = game.Bob.Zones.Sideboard.GetCards().Single();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, reverberate, game.Services.Stack.Top!)).Should().BeTrue();

        await game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Hand);
        alices.Zone.Should().Be(ZoneType.Hand);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((10, 10));
        wish.Zone.Should().Be(ZoneType.Exile);
    }
}
