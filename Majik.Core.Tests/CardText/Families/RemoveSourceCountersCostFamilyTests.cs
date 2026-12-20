using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class RemoveSourceCountersCostFamilyTests
{
    private static readonly CardEntity Artifact = new() { Name = "Fixture", TypeLine = "Artifact" };

    [Fact]
    public void AFixedCostDoesNotProveAnUnrelatedEffect()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Spincrusher")!;
        var text = PrintedLines.Of(row).Single(line => line.Text.StartsWith("Remove ", StringComparison.Ordinal)).Text;
        Grammar.Engine.ReadLine<ActivatedAbilityDef>(text, row, out _)!.Costs
            .Should().ContainSingle().Which.Should().BeOfType<CostDef.RemoveCounters>();
        new CombatRestrictionThisTurnFamily().Read(row, text).Should().BeNull();
    }

    [Theory]
    [InlineData("Remove a gold counter from this artifact", "Gold", 1)]
    [InlineData("Remove two charge counters from Fixture", "Charge", 2)]
    [InlineData("Remove three +1/+1 counters from this artifact", "+1/+1", 3)]
    public void AFixedNamedCounterCostRoundTrips(string text, string name, int count)
    {
        var grammar = Grammar.Engine.Start(Artifact);
        var cost = grammar.Read<CostDef.RemoveCounters>(NodeKind.Cost, new Phrase(text));
        cost.Should().NotBeNull();
        cost!.Counter.Should().Be(new CounterType(name));
        cost.Count.Should().Be(count);
        grammar.Render(NodeKind.Cost, cost).Should().Be(text);
        CounterType.Gold.Should().NotBe(CounterType.Charge);
    }

    [Theory]
    [InlineData("Remove an gold counter from this artifact")]
    [InlineData("Remove a gold counters from this artifact")]
    [InlineData("Remove two gold counter from this artifact")]
    [InlineData("Remove X gold counters from this artifact")]
    [InlineData("Remove any number of gold counters from this artifact")]
    [InlineData("Remove a golden counter from this artifact")]
    [InlineData("Remove a gold counter from a permanent you control")]
    [InlineData("Remove a gold counter from this creature")]
    [InlineData("Remove a gold counter from it")]
    [InlineData("Remove a gold counter from this artifact and pay {1}")]
    public void DetachedVariableAndMalformedCostsAreNotRead(string text) =>
        Grammar.Engine.Start(Artifact).Read<CostDef.RemoveCounters>(NodeKind.Cost, new Phrase(text)).Should().BeNull();
}
