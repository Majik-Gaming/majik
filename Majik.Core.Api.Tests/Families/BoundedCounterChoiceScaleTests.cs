using System.Collections;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class BoundedCounterChoiceScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheBotReadsEachCandidateOnceAndAllocatesNothingForOtherPrompts(int size)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var permanents = Enumerable.Range(0, size).Select(_ => (object)TriggerEventGame.Creature(game, you)).ToArray();
        var pool = new CountedCandidates(permanents);
        var request = new TargetRequest("up to five target creatures", 0, 5, pool)
        {
            Effect = new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 2),
        };
        var unrelated = request with { Effect = null };
        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var before = Fingerprint();

        var picked = BoundedCounterTargetPolicy.Pick(you, request);
        Assert.NotNull(picked);
        Assert.Equal(Math.Min(5, size), picked.Count);
        Assert.Equal(size, pool.Reads);
        Assert.Null(BoundedCounterTargetPolicy.Pick(you, unrelated));
        Assert.Equal(size, pool.Reads);

        var absentBytes = AllocationMeasurement.MeasureBytes(() => BoundedCounterTargetPolicy.Pick(you, unrelated)).AtMost(0);
        var presentBytes = AllocationMeasurement.MeasureBytes(() => BoundedCounterTargetPolicy.Pick(you, request)).AtMost(32_768);
        Assert.Equal(before, Fingerprint());
        output.WriteLine($"{size} candidate reads. Matching fingerprints, {absentBytes} bytes without the instruction and {presentBytes} with it.");
    }

    private sealed class CountedCandidates(object[] items) : IReadOnlyList<object>
    {
        public int Reads { get; private set; }
        public int Count => items.Length;
        public object this[int index]
        {
            get
            {
                Reads++;
                return items[index];
            }
        }

        public IEnumerator<object> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
