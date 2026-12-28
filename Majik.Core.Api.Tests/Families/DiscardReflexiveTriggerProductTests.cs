using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DiscardReflexiveTriggerProductTests
{
    public static TheoryData<string, string, string> Pairs()
    {
        var pairs = new TheoryData<string, string, string>();
        foreach (var (at, then, head, words) in TriggerProductGame.Candidates())
            if (then.Id == DrawDiscardReflexiveRow.Key && TriggerProductGame.Allowed(head, words))
                pairs.Add(at.Id, head, words);
        return pairs;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task AWatchedEventCanProduceAnIndependentDiscardTrigger(string on, string head, string words)
    {
        var products = new TriggerProductInAGameTests();
        products.ThePairIsInTheProductAndClaimed(on, head, DrawDiscardReflexiveRow.Key, words);
        await products.EachEventMakesTheInstructionHappenOnce(on, head, DrawDiscardReflexiveRow.Key, words);
        await products.TheControllerOfAStolenSourceGetsTheInstruction(on, head, DrawDiscardReflexiveRow.Key, words);
    }
}
