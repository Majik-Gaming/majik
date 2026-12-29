using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class PutSourceCountersCostFamilyTests
{
    private static readonly SimpleActivationFamily Family = new();

    [Theory]
    [InlineData("Mazemind Tome", "page", 2)]
    [InlineData("Bloodletter Quill", "blood", 1)]
    [InlineData("Netherborn Altar", "soul", 1)]
    [InlineData("Yisan, the Wanderer Bard", "verse", 1)]
    public void EachPrintedCostReadsSeparatelyFromItsInstruction(string name, string word, int lines)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var occurrences = PrintedLines.Of(card).Where(line => line.Text.Split(':')[0].Contains("Put ", StringComparison.Ordinal)).ToList();
        occurrences.Should().HaveCount(lines);
        foreach (var line in occurrences)
        {
            var grammar = Grammar.Engine.Start(card);
            var text = line.Text.Split(':')[0].Split(", ")[^1];
            var cost = grammar.Read<CostDef>(NodeKind.Cost, new Phrase(text, card)).Should().BeOfType<CostDef.PutCounters>().Which;
            cost.Counter.Name.Should().BeEquivalentTo(word);
            cost.Count.Should().Be(1);
            grammar.Render(NodeKind.Cost, cost).Should().Be(text);
            if (lines == 1) Family.Read(card, line).Should().BeNull("the rest of the instruction remains unproved");
            else Family.TryRender(Family.Read(card, line)!).Should().Be(line.RecordText);
        }
    }

    [Theory]
    [InlineData("{T}, Put an oil counter on this artifact: Scry 1.", "CounterType.Oil", 1)]
    [InlineData("{2}, {T}, Put two page counters on this artifact: Draw a card.", "CounterType.Page", 2)]
    [InlineData("{T}, Put a verse counter on Fixture: Draw a card.", "CounterType.Verse", 1)]
    public void CostRoundTripsInTheFrameCitationAndGeneratedDefinition(string line, string counter, int count)
    {
        var card = Row(line);
        var reading = Family.Read(card, line).Should().BeOfType<LineReading>().Which;
        DefinitionGenerator.Readers.Where(family => family.Read(card, line) is not null)
            .Select(family => family.Name).Should().Equal(Family.Name);
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        var frame = Family.From(reading)!;
        frame.Costs.Last().Should().BeOfType<CostDef.PutCounters>().Which.Count.Should().Be(count);
        frame.Targets.Should().BeEmpty();
        DefinitionSource.Write(DefinitionGenerator.Generate(card).Card!).Should().Contain($"new CostDef.PutCounters({counter}, {count}, ");
    }

    [Theory]
    [InlineData("Put an page counter on this artifact")]
    [InlineData("Put a oil counter on this artifact")]
    [InlineData("Put a page counters on this artifact")]
    [InlineData("Put two page counter on this artifact")]
    [InlineData("Put X page counters on this artifact")]
    [InlineData("Put a page counter on this creature")]
    [InlineData("Put a page counter on another artifact")]
    [InlineData("Put a page counter on this artifact instead")]
    [InlineData("Put a page counter on it")]
    [InlineData("Put a -1/-1 counter on this artifact")]
    [InlineData("Put a stun counter on this artifact")]
    [InlineData("Put a flying counter on this artifact")]
    [InlineData("Put a mystery counter on this artifact")]
    [InlineData("Remove a page counter on this artifact")]
    [InlineData("Put a page counter from this artifact")]
    public void RefusesMalformedAndUnprovedCosts(string text)
    {
        var card = Row($"{{T}}, {text}: Draw a card.");
        Grammar.Engine.Start(card).Read<CostDef>(NodeKind.Cost, new Phrase(text, card)).Should().BeNull();
    }

    [Theory]
    [InlineData("Put a page counter on this artifact: Draw a card.")]
    [InlineData("{T}: Put a page counter on this artifact, then draw a card for each page counter on it.")]
    [InlineData("{T}, Put a page counter on this artifact: You gain 1 life.")]
    [InlineData("{T}, Put a page counter on this artifact: Draw a card, then discard a card.")]
    [InlineData("{T}, Put a page counter on this artifact: Put a +1/+1 counter on target creature.")]
    [InlineData("{T}, Put a page counter on this artifact: Target creature can't block this turn.")]
    [InlineData("{T}, Put a page counter on this artifact: Destroy target creature.")]
    [InlineData("{T}, Put a page counter on this artifact: Put a +1/+1 counter on target creature. It can't block this turn.")]
    [InlineData("{T}, Put a page counter on this artifact: Search your library for a basic land card, put it onto the battlefield, then shuffle.")]
    [InlineData("{T}, Put a page counter on this permanent: You may play the exiled card without paying its mana cost if each player has no cards in hand.")]
    [InlineData("{X}, {T}, Put a page counter on this artifact: Draw a card.")]
    [InlineData("{T}, Put a page counter on this artifact, Put a page counter on this artifact: Draw a card.")]
    [InlineData("{T}, Put a page counter on this artifact: Draw a card. Then untap this artifact.")]
    public void UnprovedPairsAreNotClaimed(string line) =>
        DefinitionGenerator.Readers.Where(reader => reader.Read(Row(line), line) is not null).Should().BeEmpty();

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture", Layout = "normal", TypeLine = "Artifact", ManaCost = "{2}", OracleText = line,
    };
}
