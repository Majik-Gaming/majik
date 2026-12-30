using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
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

    [Theory]
    [InlineData("Burning Wish", "{1}{R}", CardType.Sorcery, ManaColor.Red)]
    [InlineData("Cunning Wish", "{2}{U}", CardType.Instant, ManaColor.Blue)]
    [InlineData("Glittering Wish", "{G}{W}", CardType.Sorcery, ManaColor.Green)]
    [InlineData("Living Wish", "{1}{G}", CardType.Sorcery, ManaColor.Green)]
    [InlineData("Death Wish", "{1}{B}{B}", CardType.Sorcery, ManaColor.Black)]
    public void AWishIsThePrintedCard(string name, string cost, CardType type, ManaColor color)
    {
        var owner = new Player("Alice", 20);

        var card = NamedCardFactory.Create(name, owner);

        card.Name.Should().Be(name);
        card.ManaCost.Should().Be(cost);
        card.HasType(type).Should().BeTrue();
        CardColors.GetColors(card).Should().Contain(color);
        card.Owner.Should().BeSameAs(owner);
        card.Controller.Should().BeSameAs(owner);
    }

    [Theory]
    [InlineData("Burning Wish", "RR", "Pyroclasm", "Lightning Bolt")]
    [InlineData("Cunning Wish", "UUU", "Counterspell", "Grizzly Bears")]
    [InlineData("Glittering Wish", "GW", "Lightning Helix", "Lightning Bolt")]
    [InlineData("Living Wish", "GG", "Grizzly Bears", "Lightning Bolt")]
    [InlineData("Living Wish", "GG", "Forest", "Lightning Bolt")]
    public async Task AWishTakesOnlyItsKindOfCard_AndExilesItself(string name, string mana, string eligible, string other)
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: [other, eligible]));
        var wish = game.Place(game.Alice, name, ZoneType.Hand);
        var taken = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == eligible);
        var left = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == other);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        taken.Zone.Should().Be(ZoneType.Hand);
        left.Zone.Should().Be(ZoneType.Sideboard);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 119.3 — half of 21, rounded up, is 11; an empty sideboard does not stop the life loss.
    [Theory]
    [InlineData(21, true)]
    [InlineData(20, false)]
    public async Task DeathWish_CostsHalfTheirLifeRoundedUp_WithOrWithoutACardToTake(int life, bool hasCard)
    {
        using var game = new TestGame(alice: new TestSeat(Life: life, Sideboard: hasCard ? ["Lightning Bolt"] : []));
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(10);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(hasCard ? ["Lightning Bolt"] : []);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task GoldenWish_TakesAnArtifactOrEnchantment_AndExilesItself()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Grizzly Bears", "Pacifism"]));
        var wish = game.Place(game.Alice, "Golden Wish", ZoneType.Hand);
        var bears = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == "Grizzly Bears");
        var pacifism = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == "Pacifism");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWWWW");

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        pacifism.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Sideboard);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 406.3 — Coax also chooses a face-up card in exile, and stays in no special zone itself.
    [Fact]
    public async Task CoaxFromTheBlindEternities_TakesAnEldraziFromExile_AndGoesToTheGraveyard()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Grizzly Bears"]));
        var coax = game.Place(game.Alice, "Coax from the Blind Eternities", ZoneType.Hand);
        var eldrazi = game.Place(game.Alice, "Thought-Knot Seer", ZoneType.Exile);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUU");

        (await game.CastAsync(game.Alice, coax)).Should().BeTrue();
        await game.ResolveAsync();

        eldrazi.Zone.Should().Be(ZoneType.Hand);
        coax.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 107.4, 119.3 — half of 13, rounded up, is 7.
    [Theory]
    [InlineData("Cruel Bargain")]
    [InlineData("Infernal Contract")]
    public async Task DrawingFourForHalfTheirLife_RoundsUp(string name)
    {
        using var game = new TestGame(
            alice: new TestSeat(Life: 13, Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]));
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(6);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(4);
        spell.Zone.Should().Be(ZoneType.Graveyard);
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
