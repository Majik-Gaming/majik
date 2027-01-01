using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>Which triggered lines the marker-counter partition claims: a mandatory, unconditional counter on the source,
/// after an event its games make happen.</summary>
[Trait("NotAGuard", "unit tests of one partition's shape")]
public sealed class MarkerCounterPartitionShapeTests
{
    private static string? Partition(string line, string type)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = type, OracleText = line };
        var reading = new TriggeredLineFamily().Read(card, PrintedLines.Of(card).Single(printed => printed.Number > 0));
        return reading?.Parameters.Split(';')[0];
    }

    [Theory]
    [InlineData("At the beginning of your upkeep, put a charge counter on this artifact.", "Artifact")]
    [InlineData("When this creature enters, put two oil counters on it.", "Creature")]
    [InlineData("At the beginning of your upkeep, put a -1/-1 counter on this creature.", "Creature")]
    [InlineData("Whenever this creature becomes the target of a spell or ability, put a -1/-1 counter on it.", "Creature")]
    public void AMandatoryCounterOnTheSource_IsThePartitions(string line, string type) =>
        Partition(line, type).Should().Be(MarkerCounterRow.Name);

    [Theory]
    [InlineData("At the beginning of your upkeep, you may put a charge counter on this artifact.", "Artifact")]
    [InlineData("At the beginning of your upkeep, if this artifact is tapped, put a charge counter on it.", "Artifact")]
    [InlineData("Whenever this creature attacks or blocks, put a -1/-1 counter on it.", "Creature")]
    [InlineData("Whenever this creature attacks, put a flying counter on it.", "Creature")]
    [InlineData("Whenever a creature dies, put a charge counter on this artifact.", "Artifact")]
    [InlineData("Whenever this creature becomes the target of a spell, put a -1/-1 counter on it.", "Creature")]
    [InlineData("Whenever this creature becomes the target of a spell or ability an opponent controls, put a -1/-1 counter on it.", "Creature")]
    [InlineData("Whenever this creature becomes the target of a spell or ability for the first time each turn, put a -1/-1 counter on it.", "Creature")]
    public void AnyOtherShape_IsNotClaimed(string line, string type) => Partition(line, type).Should().BeNull();

    // The same frame made optional or given an intervening "if" has no game here (CR 603.4, 603.5).
    [Fact]
    public void AnOptionalOrConditionalFrame_IsNotClaimed()
    {
        const string line = "At the beginning of your upkeep, put a charge counter on this artifact.";
        var card = new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = line };
        var frame = TriggeredLineFamily.Frame(
            new TriggeredLineFamily().Read(card, PrintedLines.Of(card).Single(printed => printed.Number > 0))!)!;

        TriggeredLineFamily.ProofOf(frame)!.Value.Name.Should().Be(MarkerCounterRow.Name);
        TriggeredLineFamily.ProofOf(frame with { Optional = true }).Should().BeNull();
        TriggeredLineFamily.ProofOf(frame with { If = new ConditionDef.YouControlAtLeast(1, ObjectFilter.Is(CardType.Creature)) })
            .Should().BeNull();
    }
}
