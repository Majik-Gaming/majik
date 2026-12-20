using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class SacrificeSourceFixedDrawWriterTests
{
    private static readonly SacrificeSourceFixedDrawFamily Family = new();

    [Theory]
    [InlineData("Land", "{5}{U}, {T}, Sacrifice this land: Draw two cards.", "{5}{U};2;tap;land",
        "new CostDef.Mana(\"{5}{U}\"), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisLand")]
    [InlineData("Creature — Bear", "Sacrifice this creature: Draw a card.", ";1;untapped;creature",
        "CostDef.SacrificeSelf.ThisCreature")]
    [InlineData("Artifact", "{3}{U}, Sacrifice this artifact: Draw two cards.", "{3}{U};2;untapped;artifact",
        "new CostDef.Mana(\"{3}{U}\"), CostDef.SacrificeSelf.ThisArtifact")]
    [InlineData("Artifact", "{2}, Sacrifice Draw Fixture: Draw a card.", "{2};1;untapped;named",
        "new CostDef.Mana(\"{2}\"), new CostDef.SacrificeSelf(CardName)")]
    public void TheExactSourceCostAndFixedDrawRoundTrip(string type, string line, string parameters, string costSource)
    {
        var row = Row(type, line);
        var printed = PrintedLines.Of(row).Single(occurrence => occurrence.Number > 0);
        var reading = Family.Read(row, printed).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var def = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        def.Targets.Should().BeEmpty();
        def.Timing.Should().Be(TimingDef.AnyTime);
        def.Costs[^1].Should().BeOfType<CostDef.SacrificeSelf>();
        var generated = DefinitionGenerator.Generate(row).Card.Should().BeOfType<GeneratedCard>().Which;
        generated.Definition.Faces[0].Abilities.Should().Equal(def);
        DefinitionSource.Write(generated).Should().Contain($"ArtifactSacrificeDraw.Definition(Seq.Of<CostDef>({costSource}), ");
    }

    [Theory]
    [InlineData("{2}, Sacrifice a creature: Draw a card.")]
    [InlineData("{2}, Sacrifice another creature: Draw a card.")]
    [InlineData("{2}, Sacrifice a token: Draw a card.")]
    [InlineData("{2}, Sacrifice this land: Draw a card.")]
    [InlineData("{2}, Sacrifice Another Bear: Draw a card.")]
    [InlineData("{2}, Sacrifice this creature: Target player draws a card.")]
    [InlineData("{2}, Sacrifice this creature: Draw a card. You lose 1 life.")]
    [InlineData("{2}, Sacrifice this creature: Draw a card. Activate only as a sorcery.")]
    [InlineData("{2}, Sacrifice this creature: Draw four cards equal to its power.")]
    [InlineData("{X}, Sacrifice this creature: Draw a card.")]
    [InlineData("{T}, {1}, Sacrifice this creature: Draw a card.")]
    [InlineData("{1}, Discard a card, Sacrifice this creature: Draw a card.")]
    [InlineData("Other creatures have “Flying\n{2}, Sacrifice this creature: Draw a card.\nVigilance.”")]
    [InlineData("Station\n8+ | Flying\n{2}, Sacrifice this creature: Draw a card.")]
    public void OnlyAnOwnedUnrestrictedSourceSacrificeAndFixedDrawAreRead(string text)
    {
        var row = Row("Creature — Bear", text);
        foreach (var occurrence in PrintedLines.Of(row))
            Family.Read(row, occurrence).Should().BeNull();
    }

    [Fact]
    public void TheExistingArtifactFormsKeepTheirOwnFamily()
    {
        const string text = "{1}, {T}, Sacrifice this artifact: Draw a card.";
        var row = Row("Artifact", text);
        Family.Read(row, text).Should().BeNull();
        new ArtifactSacrificeDrawFamily().Read(row, text).Should().NotBeNull();
    }

    private static CardEntity Row(string type, string text) => new()
    {
        Name = "Draw Fixture",
        Layout = "normal",
        TypeLine = type,
        ManaCost = type == "Land" ? null : "{2}",
        Power = type.StartsWith("Creature", StringComparison.Ordinal) ? "2" : null,
        Toughness = type.StartsWith("Creature", StringComparison.Ordinal) ? "2" : null,
        OracleText = text,
    };
}
