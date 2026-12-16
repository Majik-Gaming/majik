using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the Toxic reader and the numbered keyword writer")]
public sealed class ToxicFamilyWriterTests
{
    private static readonly ToxicFamily Family = new();

    [Theory]
    [InlineData("Branchblight Stalker", 2)]
    [InlineData("Paladin of Predation", 6)]
    [InlineData("Tyrranax Atrocity", 3)]
    public void ExactReadingRoundTripsAndWritesTheNumberedKeyword(string name, int value)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => l.Text == $"Toxic {value}");
        var reading = Family.Read(row, line.RecordText);
        reading.Should().Be(new LineReading("toxic", value.ToString()));
        Family.Read(row, row.OracleText!.Split('\n').Single(l => l.StartsWith("Toxic ", StringComparison.Ordinal)))
            .Should().Be(reading);
        var citation = Family.Cite(reading!);
        citation.Should().Be($"family:toxic({value})");
        Family.Uncite(citation, row).Should().Be(reading);
        Family.TryRender(reading!).Should().Be(line.RecordText);
        var marker = new AbilityDef.Keyword("Toxic") { Value = value };
        Family.Define(reading!)!.Value.Should().Equal(marker);
        var generated = Written(row);
        generated.Definition.Faces[0].Abilities.Should().ContainSingle(a => a == marker);
        DefinitionSource.Write(generated).Should().Contain($".WithKeyword(\"Toxic\", {value})");
    }

    [Theory]
    [InlineData("toxic 1")]
    [InlineData("Toxic")]
    [InlineData("Toxic 0")]
    [InlineData("Toxic 01")]
    [InlineData("Toxic +1")]
    [InlineData("Toxic -1")]
    [InlineData("Toxic X")]
    [InlineData("Toxic 99999999999")]
    [InlineData("Toxic 1.")]
    [InlineData("Toxic 1, flying")]
    [InlineData("Flying, toxic 1")]
    [InlineData("Toxic 1 as long as you control a green creature.")]
    [InlineData("Other Rats you control have toxic 1.")]
    [InlineData("Target creature gains toxic 1 until end of turn.")]
    [InlineData("Create a 1/1 colorless Phyrexian Mite artifact creature token with toxic 1.")]
    [InlineData("Front: Toxic 1")]
    public void SimilarTextDoesNotRead(string text) =>
        Family.Read(Row("Fixture", text: text), text).Should().BeNull();

    [Fact]
    public void OtherCardTypesFacesAndScopedLinesDoNotRead()
    {
        Family.Read(Pool("Ribskiff"), "Toxic 2").Should().BeNull();
        Family.Read(Row("Fixture", "Creature // Creature", "Toxic 1"), "Toxic 1").Should().BeNull();
        Family.Read(Row("Fixture", "Sorcery", "Toxic 1"), "Toxic 1").Should().BeNull();

        var scoped = Row("Fixture", text: "LEVEL 2-3\n3/3\nToxic 1", layout: "leveler");
        PrintedLines.Of(scoped).Should().Contain(l => l.Text == "Toxic 1" && l.Section.Kind == SectionKind.LevelBand);
        Family.Read(scoped, "Toxic 1").Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("X")]
    [InlineData("1;2")]
    [InlineData("1)")]
    public void MalformedParametersDoNotUnciteRenderOrDefine(string parameters)
    {
        var reading = new LineReading("toxic", parameters);
        Family.Uncite(Family.Cite(reading)).Should().BeNull();
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void DefinitionAndRenderRefuseFieldsACitationCannotCarry()
    {
        var reading = new LineReading("toxic", "1", "creature", "rider");
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
        Family.Define(new LineReading("infect", "1")).Should().BeNull();
    }

    [Fact]
    public void TheWriterWritesNumberedMarkersAndNoOtherKeyword()
    {
        IAbilitySourceWriter writer = Family;
        writer.TryWriteAbility(new AbilityDef.Keyword("Toxic") { Value = 4 }, "Fixture")!.Value.Call
            .Should().Be("WithKeyword(\"Toxic\", 4)");
        writer.TryWriteAbility(new AbilityDef.Keyword("Toxic"), "Fixture").Should().BeNull();
        writer.TryWriteAbility(new AbilityDef.Keyword("Toxic") { Value = 0 }, "Fixture").Should().BeNull();
        writer.TryWriteAbility(new AbilityDef.Keyword("Bushido") { Value = 1 }, "Fixture").Should().BeNull();
        writer.TryWriteAbility(new AbilityDef.Keyword("Flying"), "Fixture").Should().BeNull();
    }
}
