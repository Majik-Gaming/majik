using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DoubleCountersProductTests
{
    [Theory]
    [InlineData("player-draws", DoubleCountersInAGameTests.Head, DoubleCountersInAGameTests.Instruction)]
    [InlineData("self-entry", "When this creature enters", "double the number of each kind of counter on any number of target permanents")]
    [InlineData("your-step", "At the beginning of your upkeep", "double the number of +1/+1 counters on each creature you control")]
    public async Task ExistingEventsSupplyCounterSubjects(string eventId, string head, string words)
    {
        var product = new TriggerProductInAGameTests();
        product.ThePairIsInTheProductAndClaimed(eventId, head, "double-counters", words);
        await product.EachEventMakesTheInstructionHappenOnce(eventId, head, "double-counters", words);
    }
}
