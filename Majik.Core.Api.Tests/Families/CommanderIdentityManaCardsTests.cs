using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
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
    private static readonly string[] Cohort = ["Arcane Signet", "Command Tower"];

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
        CardPlayability.RefusedIn(["Commander's Sphere", "Hidden Hideout", "Opal Palace"],
            EmbeddedCardRepository.Shared).Should().HaveCount(3);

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
