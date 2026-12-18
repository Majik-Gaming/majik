using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Hideaway reader and the shared numbered-keyword writer")]
public sealed class HideawayWriterTests
{
    private readonly HideawayKeywordFamily _family = new();

    [Theory]
    [InlineData("Other nontoken creatures you control have hideaway 1.")]
    [InlineData("Search your library for an artifact card, reveal it, put it into your hand, then shuffle.")]
    [InlineData("Hideaway X")]
    [InlineData("Hideaway 2147483648")]
    [InlineData("Hideaway 0")]
    [InlineData("Hideaway 01")]
    [InlineData("Hideaway +2")]
    [InlineData("Hideaway 2 and draw a card")]
    [InlineData("Hideaway 2, flying")]
    public void RejectsLinesTheKeywordDoesNotRead(string text) =>
        _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("family:hideaway(0)")]
    [InlineData("family:hideaway(02)")]
    [InlineData("family:hideaway(2;)")]
    [InlineData("family:hideaway(1; 2)")]
    [InlineData("family:hideaway(2147483648)")]
    [InlineData("family:hideaway(2) trailing")]
    public void RejectsMalformedCitations(string citation) => _family.Uncite(citation).Should().BeNull();

    [Theory]
    [InlineData("Sorcery")]
    [InlineData("Creature — Bird // Creature — Fish")]
    public void RejectsSpellsAndMultipleFaces(string types) =>
        _family.Read(Row("Fixture", typeLine: types, text: "Hideaway 2"), "Hideaway 2").Should().BeNull();

    [Fact]
    public void RejectsALevelBandKeyword()
    {
        var row = Row("Fixture", text: "Level up {1}\nLEVEL 2-3\n3/3\nHideaway 2", layout: "leveler");
        _family.Read(row, "Hideaway 2").Should().BeNull();
    }

    [Fact]
    public void WritesNumberedTriggersInPrintedOrder()
    {
        const string text = "Hideaway 3, hideaway 1 (Reminder text)";
        var row = Row("Fixture", text: text);
        var reading = _family.Read(row, text);
        reading.Should().NotBeNull();
        _family.Uncite(_family.Cite(reading!), row).Should().Be(reading);
        _family.TryRender(reading!).Should().Be("Hideaway 3, hideaway 1");
        _family.Define(reading!)!.Value.OfType<AbilityDef.Keyword>().Select(keyword => keyword.Value)
            .Should().Equal(3, 1);

        var source = FileOf(row);
        source.Should().Contain(".WithKeyword(\"Hideaway\", 3)\n        .WithKeyword(\"Hideaway\", 1);");
        FileOf(row).Should().Be(source);
    }

    [Fact]
    public void AHideawayLandIsWrittenAsAKeywordWithItsNumber()
    {
        var row = Row("Zz Fixture Hideaway Land", typeLine: "Land", text: "Hideaway 4", cost: null, power: null, toughness: null);
        FileOf(row).Should().Contain(".WithKeyword(\"Hideaway\", 4)");
    }

    [Fact]
    public void TheProofCardsCommittedFileIsTheCommandsOutput()
    {
        var file = FileOf(Pool("Watcher for Tomorrow"));
        file.Should().Contain(".WithKeyword(\"Hideaway\", 4)").And.Contain(
            "new TriggeredAbilityDef(new TriggerDef.LeavesSelf(), new EffectDef.ReturnExiledToHand())");
    }
}
