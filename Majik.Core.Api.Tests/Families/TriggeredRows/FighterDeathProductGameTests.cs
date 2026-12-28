using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FighterDeathProductGameTests
{
    [Theory]
    [InlineData(TargetedFightInstructionGame.FightAndWatch)]
    [InlineData(TargetedFightInstructionGame.FightAndWatchWhen)]
    public async Task BothSpellingsPlayInTheTriggerProduct(string words)
    {
        const string head = "When this creature enters";
        const string on = "self-entry";
        const string then = "targeted-fight";
        var product = new TriggerProductInAGameTests();
        product.ThePairIsInTheProductAndClaimed(on, head, then, words);
        await product.EachEventMakesTheInstructionHappenOnce(on, head, then, words);
        await product.TheControllerOfAStolenSourceGetsTheInstruction(on, head, then, words);
    }
}
