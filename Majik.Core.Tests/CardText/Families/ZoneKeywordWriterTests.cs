using FluentAssertions;
using Majik.Core.CardText;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class ZoneKeywordWriterTests
{
    [Theory]
    [InlineData("Ash Barrens", "new CyclingQuality.Supertype(CardSupertype.Basic), new CyclingQuality.Type(CardType.Land)")]
    [InlineData("Shoreline Ranger", "new CyclingQuality.Subtype(CardSubtype.Island)")]
    [InlineData("Marvelous Melee", "new CyclingQuality.Supertype(CardSupertype.Basic), new CyclingQuality.Type(CardType.Land)")]
    public void TheNamedCardWritesThePrintedSearchQuality(string name, string quality) =>
        FileOf(Pool(name)).Should().Contain(quality);

    [Theory]
    [InlineData("Halflingcycling {4}", "new CyclingQuality.Subtype(CardSubtype.Halfling)")]
    [InlineData("Artifact landcycling {2}", "new CyclingQuality.Type(CardType.Artifact), new CyclingQuality.Type(CardType.Land)")]
    public void AllQualityTermsAreWrittenInOrder(string line, string quality) =>
        FileOf(Row("Zz Typecycling Fixture", text: line)).Should().Contain(quality);

    [Theory]
    [InlineData("Plainscycling {2}, nonexistentlandcycling {2}")]
    [InlineData("Unicornslandcycling {2}")]
    [InlineData("Islandcycling {2}{3}")]
    [InlineData("Islandcycling {2147483648}")]
    [InlineData("Islandcycling {2} then draw a card.")]
    [InlineData("Unearth—Discard two cards.")]
    public void UnsupportedCostsQualitiesAndListsDoNotGenerate(string line) =>
        Refused(Row("Zz Typecycling Fixture", text: line)).Should().ContainSingle();
}
