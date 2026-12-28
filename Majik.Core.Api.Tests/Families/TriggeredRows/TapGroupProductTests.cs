using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapGroupProductTests
{
    [Theory]
    [InlineData("self-entry", "When this creature enters", "tap all lands target player controls")]
    [InlineData("entry", "Whenever another creature you control enters", "tap all lands target player controls")]
    [InlineData("self-attack", "Whenever this creature attacks", "tap all artifacts")]
    [InlineData("your-step", "At the beginning of your end step", "tap all creatures your opponents control")]
    [InlineData("becomes-tapped", "Whenever this creature becomes tapped", "tap all creatures your opponents control")]
    public async Task PlaysTheInstructionOnTheExistingEvent(string eventId, string head, string words)
    {
        const string row = TapGroupSpellGame.Partition;
        var product = new TriggerProductInAGameTests();
        product.ThePairIsInTheProductAndClaimed(eventId, head, row, words);
        await product.EachEventMakesTheInstructionHappenOnce(eventId, head, row, words);
    }
}
