using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class IntrinsicColorProtectionWriterTests
{
    private static readonly IntrinsicColorProtectionFamily Family = new();

    [Theory]
    [InlineData("Protection from blue", "blue", ManaColor.Blue)]
    [InlineData("Flying, protection from red", "flying;red", ManaColor.Red)]
    [InlineData("First strike, protection from black and from green", "first strike;black;green", ManaColor.Black, ManaColor.Green)]
    [InlineData("Protection from blue, from black, and from red", "blue;black;red", ManaColor.Blue, ManaColor.Black, ManaColor.Red)]
    public void TheOwnedLineWritesItsColorsInOrder(string text, string parameters, params ManaColor[] colors)
    {
        var card = Creature(text);
        var reading = Family.Read(card, text).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(text);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        Family.Define(reading)!.Value.OfType<ColorProtectionDef>().Select(frame => frame.Color).Should().Equal(colors);

        var generated = DefinitionGenerator.Generate(card).Card.Should().BeOfType<GeneratedCard>().Which;
        var source = DefinitionSource.Write(generated);
        var previous = -1;
        foreach (var color in colors)
        {
            var position = source.IndexOf($"WithAbility(new ColorProtectionDef(ManaColor.{color}))", StringComparison.Ordinal);
            position.Should().BeGreaterThan(previous);
            previous = position;
        }
    }

    // CR 702.16h: each color is five abilities, and ProtectionDef installs one.
    [Theory]
    [InlineData("each color")]
    [InlineData("red")]
    public void TheFrameOfOneQualityRefusesColors(string quality)
    {
        var frame = () => new ProtectionDef(quality);
        frame.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("Protection from black and from Humans", "black;Humans")]
    [InlineData("Reach, protection from blue", "reach;blue")]
    public void ReadsAKeywordListWithProtectionsFromAnyOneQuality(string text, string parameters)
    {
        var card = Creature(text);
        var reading = Family.Read(card, text).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(text);
        DefinitionSource.Write(DefinitionGenerator.Generate(card).Card.Should().BeOfType<GeneratedCard>().Which)
            .Should().Contain("Protection");
    }

    [Theory]
    [InlineData("Protection from red and from red")]
    [InlineData("Protection from white;red")]
    [InlineData("Protection from white or from red")]
    [InlineData("Protection from black and red")]
    [InlineData("Protection from black, and from red")]
    [InlineData("Protection from mana value 999999999999 or greater")]
    [InlineData("Protection from all colors")]
    [InlineData("Protection from colorless")]
    [InlineData("Protection from the chosen color")]
    [InlineData("As long as it's your turn, this creature has protection from blue.")]
    [InlineData("Creatures you control get protection from blue.")]
    [InlineData("This creature has protection from white.")]
    [InlineData("STATION 2\nProtection from red")]
    [InlineData("Other creatures have \"Flying\nProtection from red\nVigilance.\"")]
    public void OtherPrintedShapesAreNotIntrinsicColors(string text)
    {
        var card = Creature(text);
        foreach (var line in PrintedLines.Of(card))
            Family.Read(card, line).Should().BeNull();
        Family.Read(card, "Protection from red").Should().BeNull();
    }

    private static CardEntity Creature(string text) => new()
    {
        Name = "Color protection fixture",
        Layout = "normal",
        ManaCost = "{2}",
        TypeLine = "Creature — Bear",
        Power = "2",
        Toughness = "2",
        OracleText = text,
    };
}
