using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6547 — the cards whose whole text the spell-cost-reduction family and the families before it prove, generated from the
/// family's definition: the deck check takes them at two, three and four seats (CR 903), and a player's game builds
/// each from its definition.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class SpellCostReductionCardsTests
{
    private static readonly string[] Cohort =
    [
        "Dragonspeaker Shaman", "Enthusiastic Mechanaut", "Geist of Saint Thalia", "Goreclaw, Terror of Qal Sisma",
        "Iron Lad, Young Avenger", "Jukai Naturalist", "Kinjalli's Caller", "Knight of the Stampede", "Mana Matrix",
        "Mocking Sprite", "Planar Gate", "Sapphire Medallion",
        "Starnheim Aspirant", "Starnheim Courser", "Stinkdrinker Daredevil", "Transcendent Envoy", "Voyager Quickwelder",
    ];

    [Fact]
    public void EveryCard_PassesTheDeckCheck_AndAPlayersGameBuildsItFromItsDefinition()
    {
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();
        CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 4).Should().BeEmpty();

        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in Cohort)
            ((Card)game.Place(game.Carol, name)).Definition.Should().NotBeNull(name);
    }

    // Artist's Talent's reduction is the second level of a Class: it applies once that level is gained, so the card is not
    // read as a battlefield line of the family and stays with its own proof.
    [Fact]
    public void ALineOfAClassLevel_IsNoLineOfTheFamilyGame()
    {
        var talent = EmbeddedCardRepository.Shared.GetByName("Artist's Talent")!;
        Majik.Core.CardText.PrintedLines.Of(talent).Where(l => l.Number > 0 && l.Section.Kind == Majik.Core.CardText.SectionKind.None)
            .Should().NotContain(l => l.Text.Contains("less to cast", StringComparison.Ordinal));
    }
}
