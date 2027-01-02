using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The costs a player chooses objects for, on the simple activated frame: tapping other permanents, sacrificing
/// several, returning permanents, discarding a card and removing counters from the source (CR 118.3, 601.2h, 602.2b).</summary>
[Trait("Category", "Guard")]
public sealed class SimpleActivationCostRowTests
{
    private static readonly SimpleActivationFamily Family = new();

    [Theory]
    [InlineData("Creature — Dragon", "Tap two untapped artifacts you control: Draw a card.", "new CostDef.TapPermanents(2, \"artifacts\")")]
    [InlineData("Creature — Wizard", "{1}, Tap another untapped Wizard you control: Draw a card.", "new CostDef.TapPermanents(1, \"Wizard\", excludeSource: true)")]
    [InlineData("Creature — Human", "{1}{U}, Sacrifice two artifacts: Draw a card.", "2, \"two artifacts\")")]
    [InlineData("Creature — Elf", "Sacrifice two other creatures: You gain 2 life.", "ObjectFilter.Other")]
    [InlineData("Creature — Spirit", "{4}, Return a land you control to its owner's hand: Draw a card.", "new CostDef.ReturnPermanents(1, \"a land\")")]
    [InlineData("Creature — Leviathan", "Return three lands you control to their owner's hand: Return this creature to its owner's hand.", "new CostDef.ReturnPermanents(3, \"three lands\")")]
    [InlineData("Creature — Human", "{1}, Discard a card: Draw a card.", "new CostDef.Discard(1)")]
    [InlineData("Artifact", "Remove a charge counter from this artifact: Draw a card.", "new CostDef.RemoveCounters(")]
    public void ACostOfChosenObjectsRoundTrips(string type, string line, string source)
    {
        var row = Row(type, line);
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;

        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        Family.Uncite(Family.Cite(reading)).Should().Be(reading);
        DefinitionSource.Write(DefinitionGenerator.Generate(row).Card!).Should().Contain(source);
    }

    [Theory]
    [InlineData("Sacrifice two creatures and this creature: Draw a card.")]
    [InlineData("Sacrifice X creatures: Draw a card.")]
    [InlineData("Sacrifice two creature: Draw a card.")]
    [InlineData("Tap X untapped creatures you control: Draw a card.")]
    [InlineData("Return a land to its owner's hand: Draw a card.")]
    [InlineData("Return another creature you control to its owner's hand: Draw a card.")]
    [InlineData("Return an untapped Island you control to its owner's hand: Draw a card.")]
    [InlineData("Return a non-Lair land you control to its owner's hand: Draw a card.")]
    [InlineData("Return an enchantment to its owner's hand: Draw a card.")]
    [InlineData("Return two land you control to their owner's hand: Draw a card.")]
    [InlineData("Return a land you control to your hand: Draw a card.")]
    [InlineData("Return an unblocked attacking Rogue you control to its owner's hand: Draw a card.")]
    [InlineData("Remove a +1/+1 counter from a creature you control: Draw a card.")]
    [InlineData("Put a page counter on this artifact: Draw a card.")]
    public void ANeighboringCostIsNotRead(string text)
    {
        var row = Row("Creature — Cleric", text);
        foreach (var occurrence in PrintedLines.Of(row))
            Family.Read(row, occurrence).Should().BeNull();
    }

    private static CardEntity Row(string type, string text) => new()
    {
        Name = "Frame Fixture",
        Layout = "normal",
        TypeLine = type,
        ManaCost = "{2}",
        Power = type.Contains("Creature", StringComparison.Ordinal) ? "2" : null,
        Toughness = type.Contains("Creature", StringComparison.Ordinal) ? "2" : null,
        OracleText = text,
    };
}
