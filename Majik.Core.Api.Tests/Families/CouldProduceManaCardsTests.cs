using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6520 — the cards whose "mana that a land could produce" line the family proves: a player's game and the deck
/// check take each of them, at two seats and at three (CR 903), and each is built from its definition.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CouldProduceManaCardsTests
{
    private static readonly string[] Cohort =
    [
        "Exotic Orchard", "Fellwar Stone", "Harvester Druid", "Naga Vitalist", "Quirion Explorer", "Reflecting Pool",
        "Star Compass", "Sylvok Explorer",
    ];

    [Fact]
    public void EveryCard_PassesTheDeckCheck_AndAPlayersGameBuildsItFromItsDefinition()
    {
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in Cohort)
            ((Card)game.Place(game.Carol, name)).Definition.Should().NotBeNull(name);
    }

    // One ability for each type the set may hold, in WUBRG then C order, and one that makes no mana (CR 605.2).
    [Theory]
    [InlineData("Exotic Orchard", "W U B R G -")]
    [InlineData("Fellwar Stone", "W U B R G -")]
    [InlineData("Quirion Explorer", "W U B R G -")]
    [InlineData("Sylvok Explorer", "W U B R G -")]
    [InlineData("Harvester Druid", "W U B R G -")]
    [InlineData("Star Compass", "W U B R G -")]
    [InlineData("Reflecting Pool", "W U B R G C -")]
    [InlineData("Naga Vitalist", "W U B R G C -")]
    public void EachCard_HasOneManaAbilityForEachTypeOfItsSet_AndOneForNone(string name, string outputs)
    {
        using var game = new TestGame();

        var card = game.Place(game.Alice, name);

        card.Abilities.OfType<ManaAbility>()
            .Select(a => a.ManaGenerated.IsZero ? "-" : a.ManaGenerated.ToBraceString().Trim('{', '}'))
            .Should().Equal(outputs.Split(' '));
    }

    // CR 602.5a, 605.1a — {T} is the cost: a tapped permanent has no usable ability, with a type in its set or without.
    [Theory]
    [InlineData("Exotic Orchard")]
    [InlineData("Fellwar Stone")]
    [InlineData("Reflecting Pool")]
    [InlineData("Star Compass")]
    public void ATappedCard_HasNoUsableAbility(string name)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Forest");
        using var scope = game.Game.EnterScope();

        card.Tap();

        card.Abilities.OfType<ManaAbility>().Should().NotContain(a => a.CanActivate());
    }

    // Cactus Preserve's mana line is the family's; its animate line is not proved, so the card stays refused.
    [Fact]
    public void CactusPreserve_StaysRefused() =>
        CardPlayability.RefusedIn(["Cactus Preserve"], EmbeddedCardRepository.Shared).Should().ContainSingle();
}
