using System.Collections;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void ChoosingTheDiscardReadsEachCandidateOnce(int count)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var candidates = new CountedHand(card, count);
        var rated = new DiscardReflexivePolicy.Choices(candidates, new ActionResultCondition(), new DiscardReflexivePolicy.Gain(3));

        var selected = DiscardReflexivePolicy.Pick(game.Alice, rated, optional: false);

        Assert.Same(count == 0 ? null : card, selected);
        Assert.Equal(count, candidates.Reads);
    }

    private sealed class CountedHand(ICard card, int count) : IReadOnlyList<ICard>
    {
        public int Count => count;
        public int Reads { get; private set; }

        public ICard this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
                Reads++;
                return card;
            }
        }

        public IEnumerator<ICard> GetEnumerator()
        {
            for (var i = 0; i < count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
