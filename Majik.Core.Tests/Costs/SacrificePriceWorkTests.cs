using System.Collections;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class SacrificePriceWorkTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AThresholdPickerReadsEachCandidateOnce(int count)
    {
        using var game = new TestGame();
        var cards = Enumerable.Range(0, count).Select(_ => (ICard)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var payer = new ObjectCostSelection(ObjectCostAction.Sacrifice, ObjectFilter.Any, 0, null,
            new ObjectCostGroup(MinimumTotalPower: 12, Range: new()));
        var options = new CountedCards(cards);
        IReadOnlyList<ICard> choices = [];
        var measured = AllocationMeasurement.MeasureWarmBytes(() =>
        {
            options.Reset();
            choices = payer.PowerOptions(options, []);
        }).AtMost(512 + 96 * count, "One set of candidates and options per threshold choice.");

        Assert.Equal(count, options.Visits);
        Assert.Equal(count < 6 ? 0 : count, choices.Count);
        output.WriteLine($"{options.Visits} candidate visits, {measured} bytes");
    }

    private sealed class CountedCards(IReadOnlyList<ICard> cards) : IReadOnlyList<ICard>
    {
        public int Count => cards.Count;
        public int Visits { get; private set; }
        public ICard this[int index]
        {
            get
            {
                Visits++;
                return cards[index];
            }
        }
        public void Reset() => Visits = 0;
        public IEnumerator<ICard> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
