using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Fabricate reader and the shared numbered-keyword writer")]
public sealed class FabricateWriterTests
{
    private readonly FabricateFamily _family = new();

    [Theory]
    [InlineData("Other nontoken creatures you control have fabricate 1.")]
    [InlineData("Search your library for an artifact card, reveal it, put it into your hand, then shuffle.")]
    [InlineData("Fabricate X")]
    [InlineData("Fabricate 2147483648")]
    [InlineData("Fabricate 0")]
    [InlineData("Fabricate 01")]
    [InlineData("Fabricate +2")]
    [InlineData("Fabricate 2 and draw a card")]
    [InlineData("Fabricate 2, flying")]
    public void RejectsLinesTheKeywordDoesNotRead(string text) =>
        _family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Theory]
    [InlineData("family:fabricate(0)")]
    [InlineData("family:fabricate(02)")]
    [InlineData("family:fabricate(2;)")]
    [InlineData("family:fabricate(1; 2)")]
    [InlineData("family:fabricate(2147483648)")]
    [InlineData("family:fabricate(2) trailing")]
    public void RejectsMalformedCitations(string citation) => _family.Uncite(citation).Should().BeNull();

    [Theory]
    [InlineData("Sorcery")]
    [InlineData("Creature — Bird // Creature — Fish")]
    public void RejectsSpellsAndMultipleFaces(string types) =>
        _family.Read(Row("Fixture", typeLine: types, text: "Fabricate 2"), "Fabricate 2").Should().BeNull();

    [Fact]
    public void RejectsALevelBandKeyword()
    {
        var row = Row("Fixture", text: "Level up {1}\nLEVEL 2-3\n3/3\nFabricate 2", layout: "leveler");
        _family.Read(row, "Fabricate 2").Should().BeNull();
    }

    [Fact]
    public void WritesNumberedTriggersInPrintedOrder()
    {
        const string text = "Fabricate 3, fabricate 1 (Reminder text)";
        var row = Row("Fixture", text: text);
        var reading = _family.Read(row, text);
        reading.Should().NotBeNull();
        _family.Uncite(_family.Cite(reading!), row).Should().Be(reading);
        _family.TryRender(reading!).Should().Be("Fabricate 3, fabricate 1");
        _family.Define(reading!)!.Value.OfType<AbilityDef.Keyword>().Select(keyword => keyword.Value)
            .Should().Equal(3, 1);

        var source = FileOf(row);
        source.Should().Contain(".WithKeyword(\"Fabricate\", 3)\n        .WithKeyword(\"Fabricate\", 1);");
        FileOf(row).Should().Be(source);
    }
}
