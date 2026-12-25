using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Item 355933058, slice 1: an intervening "if" (CR 603.4) about the players and the battlefield is a side of the
/// triggered product.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TriggerConditionClaimTests
{
    [Fact]
    public void AnEntryThatAsksWhatYouControlIsClaimedByTheProduct()
    {
        var frame = TriggerProductGame.Frame("When this creature enters", "if you control an artifact, draw a card");

        Assert.NotNull(frame.If);
        Assert.Equal(WatchedEventPartition.Name, TriggeredLineFamily.ProofOf(frame)?.Name);
    }
}
