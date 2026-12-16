using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class CyclingWriterTests
{
    [Theory]
    [InlineData("Barkhide Mauler")]
    [InlineData("Blasted Landscape")]
    [InlineData("Coastal Peak")]
    [InlineData("Festering Thicket")]
    [InlineData("Glittering Massif")]
    [InlineData("Hundroog")]
    [InlineData("Keeneye Aven")]
    [InlineData("Macetail Hystrodon")]
    [InlineData("Pendrell Drake")]
    [InlineData("Polluted Mire")]
    [InlineData("Primoc Escapee")]
    [InlineData("Rain-Slicked Copse")]
    [InlineData("Sandbar Merfolk")]
    [InlineData("Sandbar Serpent")]
    [InlineData("Umbral Expanse")]
    public void EveryCardInTheSliceCanBeWritten(string name) =>
        FileOf(Pool(name)).Should().Contain("WithAbility(new CyclingDef(");

    [Theory]
    [InlineData("Cycling {1}{U}", "new CostDef.Mana(\"{1}{U}\")")]
    [InlineData("Cycling {W/U}", "new CostDef.Mana(\"{W/U}\")")]
    [InlineData("Cycling {X}{2}{R}", "new CostDef.Mana(\"{X}{2}{R}\")")]
    [InlineData("Cycling—Pay 2 life.", "new CostDef.Life(2)")]
    public void TheFrameWritesThePrintedPrice(string line, string price)
    {
        var card = Written(Row("Zz Cycling Fixture", text: line));
        var ability = card.Definition.Faces[0].Abilities.Should().ContainSingle().Which;
        ability.Should().BeOfType<CyclingDef>();
        AbilitySource.PrintedLine(ability, out _).Should().Be(line);
        DefinitionSource.Write(card).Should().Contain($"new CyclingDef({price})");
    }

    [Theory]
    [InlineData("Cycling {2}, flying")]
    [InlineData("Cycling {2}. Draw a card.")]
    [InlineData("Cycling {2}{T}")]
    [InlineData("Cycling {2}{3}")]
    [InlineData("Cycling {2147483647}{C}")]
    [InlineData("Cycling {E}")]
    [InlineData("Cycling {2147483648}")]
    [InlineData("Cycling—Pay 2147483648 life.")]
    [InlineData("Cycling—Sacrifice a land.")]
    [InlineData("Islandcycling {2}")]
    public void OtherTextOrUnsupportedPricesCannotWritePlainCycling(string line)
    {
        var family = new CyclingFamily();
        var reading = family.Read(null, line);
        (reading is null ? null : family.Define(reading)).Should().BeNull();
    }
}
