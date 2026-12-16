using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the Wither reader and the shared keyword writer")]
public sealed class WitherFamilyWriterTests
{
    private static readonly WitherFamily Family = new();

    [Theory]
    [InlineData("Harvest Gwyllion")]
    [InlineData("Rustrazor Butcher")]
    public void ExactReadingRoundTripsAndWritesTheKeyword(string name)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => l.Text == "Wither");
        var reading = Family.Read(row, line.RecordText);
        reading.Should().Be(new LineReading("wither", "this"));
        Family.Read(row, row.OracleText!.Split('\n').Single(l => l.StartsWith("Wither (", StringComparison.Ordinal)))
            .Should().Be(reading);
        var citation = Family.Cite(reading!);
        citation.Should().Be("family:wither(this)");
        Family.Uncite(citation, row).Should().Be(reading);
        Family.TryRender(reading!).Should().Be(line.RecordText);
        var marker = new AbilityDef.Keyword("Wither");
        Family.Define(reading!)!.Value.Should().Equal(marker);
        var generated = Written(row);
        generated.Definition.Faces[0].Abilities.Should().ContainSingle(a => a == marker);
        DefinitionSource.Write(generated).Should().Contain(".WithKeyword(\"Wither\")");
    }

    [Theory]
    [InlineData("wither")]
    [InlineData("Wither.")]
    [InlineData("Wither 2")]
    [InlineData("First strike, wither")]
    [InlineData("Wither, lifelink")]
    [InlineData("Target creature gains wither until end of turn.")]
    [InlineData("All damage is dealt as though its source had wither.")]
    [InlineData("This creature has wither as long as you control a green creature.")]
    [InlineData("Front: Wither")]
    public void SimilarTextDoesNotRead(string text) =>
        Family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Fact]
    public void SpellFacesAndScopedKeywordsDoNotRead()
    {
        Family.Read(Pool("Puncture Blast"), "Wither").Should().BeNull();
        Family.Read(Row("Fixture", "Creature // Creature", "Wither"), "Wither").Should().BeNull();

        var scoped = Row("Fixture", text: "LEVEL 2-3\n3/3\nWither", layout: "leveler");
        PrintedLines.Of(scoped).Should().Contain(l => l.Text == "Wither" && l.Section.Kind == SectionKind.LevelBand);
        Family.Read(scoped, "Wither").Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("This")]
    [InlineData("this;")]
    [InlineData("this;2")]
    [InlineData("this)")]
    public void MalformedParametersDoNotUnciteRenderOrDefine(string parameters)
    {
        var reading = new LineReading("wither", parameters);
        Family.Uncite(Family.Cite(reading)).Should().BeNull();
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void DefinitionAndRenderRefuseFieldsACitationCannotCarry()
    {
        var reading = new LineReading("wither", "this", "creature", "rider");
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
        Family.Define(new LineReading("infect", "this")).Should().BeNull();
    }
}
