using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5003 — the cards whose "commander's color identity" line the family proves: a player's game and the deck check
/// take each of them, at two seats and at three (CR 903), and each is built from its definition.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CommanderIdentityManaCardsTests
{
    private const string Sphere = "Commander's Sphere";
    private static readonly string[] Cohort = ["Arcane Signet", "Command Tower", Sphere];

    [Fact]
    public void EveryCard_PassesTheDeckCheck_AndAPlayersGameBuildsItFromItsDefinition()
    {
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in Cohort)
            ((Card)game.Place(game.Carol, name)).Definition.Should().NotBeNull(name);
    }

    // One ability for each color the identity may hold, in WUBRG order, and one that makes no mana (CR 605.2): there is
    // no {C}, because "any color" is never colorless (CR 105.1).
    [Theory]
    [InlineData("Command Tower")]
    [InlineData("Arcane Signet")]
    [InlineData(Sphere)]
    public void EachCard_HasOneManaAbilityForEachColor_AndOneForNone(string name)
    {
        using var game = new TestGame();

        var card = game.Place(game.Alice, name);

        card.Abilities.OfType<ManaAbility>()
            .Select(a => a.ManaGenerated.IsZero ? "-" : a.ManaGenerated.ToBraceString().Trim('{', '}'))
            .Should().Equal("W", "U", "B", "R", "G", "-");
    }

    // The other lines of the cards that print the clause are not proved: they stay refused until their own families.
    [Fact]
    public void TheOtherCardsThatPrintTheClause_StayRefused() =>
        CardPlayability.RefusedIn(["Hidden Hideout", "Opal Palace"],
            EmbeddedCardRepository.Shared).Should().HaveCount(2);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sphere_DrawsAfterTappingForMana_EvenInResponseToRemoval(bool fourSeats)
    {
        var deck = ScenarioKit.Library;
        var extra = fourSeats ? new TestSeat(Commanders: ["Isamaru, Hound of Konda"], Deck: deck) : null;
        using var game = new TestGame(format: GameFormat.Commander, playersGame: true,
            alice: new(Commanders: ["Aurelia, the Warleader"], Deck: deck),
            bob: new(Commanders: ["Tasigur, the Golden Fang"], Deck: deck), carol: extra, dave: extra);
        CardPlayability.RefusedIn([Sphere], EmbeddedCardRepository.Shared, seats: game.Players.Count).Should().BeEmpty();
        var sphere = (Permanent)game.Place(game.Alice, Sphere);
        (await CouldProduceManaGames.TapForEach(game, game.Alice, sphere)).Should().Be("WR");
        sphere.IsTapped.Should().BeTrue();
        var removal = game.Place(game.Bob, "Naturalize", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        (await game.CastAsync(game.Bob, removal, sphere)).Should().BeTrue();
        var top = game.Alice.Zones.Library.GetCards().First();
        var hand = game.Alice.Zones.Hand.GetCards().ToArray();
        var mana = game.Alice.ManaPool.Units.ToArray();

        (await game.ActivateAsync(game.Alice, ArtifactSacrificeDrawGame.AbilityOf(sphere, ""))).Should().BeTrue();
        sphere.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().Equal(hand, "drawing is the effect, not part of the cost");
        game.Alice.ManaPool.Units.Should().Equal(mana);

        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().Equal([.. hand, top]);
        game.Alice.ManaPool.Units.Should().Equal(mana);
        removal.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task OpponentsKarn_StopsBothSphereAbilities()
    {
        using var game = new TestGame(format: GameFormat.Commander, playersGame: true,
            alice: new(Commanders: ["Aurelia, the Warleader"], Deck: ScenarioKit.Library),
            bob: new(Commanders: ["Isamaru, Hound of Konda"], Deck: ScenarioKit.Library));
        var sphere = (Permanent)game.Place(game.Bob, Sphere);
        var karn = game.Place(game.Alice, "Karn, the Great Creator", ZoneType.Hand);
        game.AddMana(game.Alice, "4");
        (await game.CastAsync(game.Alice, karn)).Should().BeTrue();
        await game.ResolveAsync();
        karn.Zone.Should().Be(ZoneType.Battlefield);

        CouldProduceManaGames.Usable(game, sphere).Should().BeEmpty("CR 602.5: the mana abilities are prevented");
        (await game.ActivateAsync(game.Bob, ArtifactSacrificeDrawGame.AbilityOf(sphere, ""))).Should().BeFalse();
        sphere.IsTapped.Should().BeFalse();
        sphere.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.ManaPool.Total.Should().Be(0);
    }

    // #5003 step 2 — Path of Ancestry has the clause with its rider and the tapped entry, both proved: it is taken at
    // two seats and at three, and is built from its definition, its clause making mana that carries the rider.
    [Fact]
    public void PathOfAncestry_PassesTheDeckCheck_AndItsManaCarriesTheRider()
    {
        CardPlayability.RefusedIn(["Path of Ancestry"], EmbeddedCardRepository.Shared, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn(["Path of Ancestry"], EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        var path = (Card)game.Place(game.Carol, "Path of Ancestry");

        path.Definition.Should().NotBeNull();
        var mana = path.Abilities.OfType<ManaAbility>().ToList();
        mana.Select(a => a.ManaGenerated.IsZero ? "-" : a.ManaGenerated.ToBraceString().Trim('{', '}'))
            .Should().Equal("W", "U", "B", "R", "G", "-");
        mana.Where(a => !a.ManaGenerated.IsZero).Should().OnlyContain(a => a.Rider != null && a.Rider.Description.Contains("scry 1"));
        mana.Single(a => a.ManaGenerated.IsZero).Rider.Should().BeNull("the ability that adds no mana has nothing to spend");
    }
}
