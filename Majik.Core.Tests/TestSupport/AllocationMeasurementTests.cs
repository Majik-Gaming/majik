using System.Runtime.CompilerServices;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.TestSupportGuards;

public sealed class AllocationMeasurementTests(ITestOutputHelper output)
{
    [Fact]
    public void AOneOffAllocationDuringMeasurementStillAllowsAZeroBytePass()
    {
        var pass = 0;
        byte[]? allocation = null;

        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            // The first call is warmup. Allocate in the first measured pass.
            if (++pass == 2)
                allocation = new byte[624];
        });

        Assert.NotNull(allocation);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void AnAllocationOnEveryCallProducesAPositiveMinimum()
    {
        byte[]? allocation = null;
        var bytes = AllocationMeasurement.MinimumBytes(() => allocation = new byte[1]);

        GC.KeepAlive(allocation);
        Assert.True(bytes > 0);
    }

    [Fact]
    public void AnAllocationOnTheFirstCallAfterAChangeShowsInEveryPass()
    {
        var changed = false;
        byte[]? allocation = null;

        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            if (changed) allocation = new byte[1];
            changed = false;
        }, beforeEachPass: () => changed = true);

        GC.KeepAlive(allocation);
        Assert.True(bytes > 0);
    }

    [Fact]
    public void PairedMeasurementsKeepBothValuesFromTheSamePass()
    {
        var pass = 0;
        var (baselineSamples, candidateSamples) = AllocationMeasurement.MeasurePairedBytes(
            () => GC.KeepAlive(new byte[++pass % 2 == 0 ? 32 : 2_048]),
            () => GC.KeepAlive(new byte[pass % 2 == 0 ? 2_048 : 32]));
        var (baseline, candidate) = (baselineSamples.RequireClean(), candidateSamples.RequireClean());

        Assert.True(Math.Max(baseline, candidate) >= 2_048);
        Assert.InRange(Math.Min(baseline, candidate), 32, 256);
    }

    [Fact]
    public void APairThatIsNeverCleanTogetherIsMeasuredOneSideAtATime()
    {
        var (baseline, candidate) = AllocationMeasurement.MeasurePairedBytes(
            () => GC.KeepAlive(new byte[32]),
            () =>
            {
                GC.KeepAlive(new byte[32]);
                GC.Collect(0);
            });

        var bytes = baseline.RequireClean();
        Assert.Equal(bytes, candidate.AtMost(bytes));
        Assert.Throws<InvalidOperationException>(() => candidate.AtMost(bytes - 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACollectionDuringWarmupOrMeasurementDiscardsThePass(bool collectInSetup)
    {
        var pass = 0;
        byte[]? allocation = null;
        var bytes = AllocationMeasurement.MinimumWarmBytes(() =>
        {
            if (pass == 2)
            {
                if (!collectInSetup) GC.Collect(0);
                return;
            }
            allocation = new byte[1];
        }, warmEachPass: () =>
        {
            if (++pass == 2 && collectInSetup) GC.Collect(0);
        });

        GC.KeepAlive(allocation);
        Assert.True(bytes > 0);
        Assert.True(pass >= 7, $"Expected a retry after a collection, ran {pass} passes.");
    }

    [Fact]
    public void ACollectionBeforeTheSampleWindowDoesNotDiscardThePass()
    {
        byte[]? allocation = null;
        var bytes = AllocationMeasurement.MinimumBytes(
            () => allocation = new byte[1], beforeEachPass: static () => GC.Collect(0));

        GC.KeepAlive(allocation);
        Assert.InRange(bytes, 1, 128);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpentInitialBudgetDoesNotHideALaterCleanPass(bool alwaysAllocates)
    {
        var pass = 0;
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            if (alwaysAllocates || pass is > 1 and <= 11)
                GC.KeepAlive(new byte[256]);
            if (pass is > 1 and <= 11)
                GC.Collect(0);
        }, beforeEachPass: () => pass++, retryBudget: ExpireOnlyTheShortBudget);

        if (alwaysAllocates)
        {
            var error = Assert.Throws<InvalidOperationException>(() => samples.AtMost(0));
            Assert.Contains("Allocation budget exceeded", error.Message);
        }
        else
        {
            Assert.Equal(0, samples.AtMost(0));
        }
        Assert.True(pass > 11);
    }

    [Fact]
    public void AHeavyBatchStopsWhenTheShortBudgetExpires()
    {
        var passes = 0;
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            GC.KeepAlive(new byte[1024 * 1024]);
            GC.Collect(0);
        }, beforeEachPass: () => passes++, retryBudget: ExpireOnlyTheShortBudget);

        Assert.Equal(6, passes);
        Assert.Contains("after 5 attempts", Assert.Throws<InvalidOperationException>(() => samples.RequireClean()).Message);
    }

    [Fact]
    public void WarmupBytesCountTowardTheRetryCutoffButNotTheAssertion()
    {
        var warmups = 0;
        var samples = AllocationMeasurement.MeasureWarmBytes(static () => { }, warmEachPass: () =>
        {
            warmups++;
            GC.KeepAlive(new byte[1024 * 1024]);
            GC.Collect(0);
        }, retryBudget: ExpireOnlyTheShortBudget);

        Assert.Equal(6, warmups);
        Assert.Equal(0, samples.AtMost(0));
    }

    [Fact]
    public void AHeavyPairUsesTheShortBudgetTogetherAndTheLongBudgetForEachSmallSide()
    {
        var baselinePasses = 0;
        var candidatePasses = 0;
        var (baseline, candidate) = AllocationMeasurement.MeasurePairedBytes(() =>
        {
            baselinePasses++;
            AllocateAndCollect();
        }, () =>
        {
            candidatePasses++;
            AllocateAndCollect();
        }, beforeEachPass: null, beforeCandidate: null, retryBudget: ExpireAfterTwoExtraAttempts);

        // One warmup and five attempts as a pair, then one warmup and seven attempts on each side.
        Assert.Equal(14, baselinePasses);
        Assert.Equal(14, candidatePasses);
        Assert.Contains("after 7 attempts", Assert.Throws<InvalidOperationException>(() => baseline.RequireClean()).Message);
        Assert.Contains("after 7 attempts", Assert.Throws<InvalidOperationException>(() => candidate.RequireClean()).Message);

        static void AllocateAndCollect()
        {
            GC.KeepAlive(new byte[600 * 1024]);
            GC.Collect(0);
        }
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 128)]
    public void IfEverySmallPassCollectsTheMeasurementReportsTheAttemptCount(bool reachAttemptCap, int expectedAttempts)
    {
        var samples = AllocationMeasurement.MeasureBytes(() => GC.Collect(0), beforeEachPass: null,
            retryBudget: reachAttemptCap ? ExpireOnlyTheShortBudget : ExpireAfterTwoExtraAttempts);
        var error = Assert.Throws<InvalidOperationException>(() => samples.RequireClean());

        Assert.Contains($"Allocation not measured: 0 of 5 clean passes after {expectedAttempts} attempts", error.Message);
        Assert.Contains("Smallest disturbed sample: 0 bytes", error.Message);
    }

    private static Func<bool> ExpireOnlyTheShortBudget(TimeSpan budget) => () => budget > TimeSpan.FromSeconds(2);

    private static Func<bool> ExpireAfterTwoExtraAttempts(TimeSpan budget)
    {
        var remaining = budget > TimeSpan.FromSeconds(2) ? 2 : 0;
        return () => remaining-- > 0;
    }

    [Fact]
    public void AnAlwaysDisturbedBatchThatMeetsTheLimitProvesTheBound()
    {
        var samples = AllocationMeasurement.MeasureBytes(() => GC.Collect(0));

        Assert.Equal(0, samples.AtMost(0));
    }

    [Fact]
    public void AnAlwaysDisturbedBatchAboveTheLimitIsNotMeasured()
    {
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            GC.KeepAlive(new byte[256]);
            GC.Collect(0);
        });

        var error = Assert.Throws<InvalidOperationException>(() => samples.AtMost(100));
        Assert.Contains("Allocation not measured", error.Message);
        Assert.Contains("Smallest disturbed sample:", error.Message);
        Assert.Contains("Limit 100 bytes", error.Message);
    }

    [Fact]
    public void ACleanBatchAboveTheLimitReportsMeasuredBytes()
    {
        var samples = AllocationMeasurement.MeasureBytes(() => GC.KeepAlive(new byte[256]));

        var error = Assert.Throws<InvalidOperationException>(() => samples.AtMost(100));
        Assert.Contains($"Allocation budget exceeded: {samples.RequireClean():N0} bytes measured, limit 100 bytes", error.Message);
    }

    [Fact]
    public void ACombinedBoundPreservesACollectionInOneOfItsBatches()
    {
        var sum = AllocationMeasurement.Samples.Sum(
            [new AllocationMeasurement.Samples(64, null, 5), new AllocationMeasurement.Samples(null, 128, 8)]);

        Assert.Equal(192, sum.AtMost(192));
        Assert.Throws<InvalidOperationException>(() => sum.RequireClean());
        Assert.Contains("Allocation not measured",
            Assert.Throws<InvalidOperationException>(() => sum.AtMost(191)).Message);
    }

    [Fact]
    public void ACollectionBetweenKnownAllocationsPreservesTheByteCount()
    {
        bool collect = false;
        byte[]? first = null;
        byte[]? second = null;
        void Allocate()
        {
            first = new byte[128];
            if (collect) GC.Collect(0);
            second = new byte[512];
        }

        var expected = AllocationMeasurement.MeasureBytes(Allocate).RequireClean();
        Assert.True(expected >= 640);
        collect = true;
        var disturbed = AllocationMeasurement.MeasureBytes(Allocate);
        Assert.Throws<InvalidOperationException>(() => disturbed.RequireClean());
        var actual = disturbed.ForGrowthBaseline();
        Assert.Equal(expected, actual);
        Assert.Equal(expected, disturbed.AtMost(expected));
        output.WriteLine($"Known allocations measured {expected} bytes without collection and {actual} with collection.");
        GC.KeepAlive(first);
        GC.KeepAlive(second);
    }

    [Fact]
    public void AgreeingDisturbedPassesProvideTheSmallestBaseline()
    {
        byte[]? held = null;
        var call = 0;
        var known = AllocationMeasurement.MeasureBytes(() => held = new byte[1024]).RequireClean();
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            held = new byte[++call % 2 == 0 ? 1024 : 1032];
            GC.Collect(0);
        });

        Assert.Equal(known, samples.ForGrowthBaseline());
        GC.KeepAlive(held);
    }

    [Fact]
    public void DisagreeingDisturbedPassesDoNotProvideABaseline()
    {
        byte[]? held = null;
        var size = 0;
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            held = new byte[size += 1024];
            GC.Collect(0);
        });

        var error = Assert.Throws<InvalidOperationException>(() => samples.ForGrowthBaseline());
        Assert.Contains("Allocation not measured", error.Message);
        GC.KeepAlive(held);
    }

    [Fact]
    public void ADeadWeakCacheCanInflateEveryDisturbedSampleByTheSameAmount()
    {
        var cache = new WeakReference<byte[]>(null!);
        byte[]? rebuilt = null;
        var collect = false;

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Warm() => cache.SetTarget(new byte[4096]);

        void Read()
        {
            if (collect)
                GC.Collect();
            if (!cache.TryGetTarget(out _))
            {
                rebuilt = new byte[4096];
                cache.SetTarget(rebuilt);
            }
        }

        var clean = AllocationMeasurement.MeasureBytes(Read, beforeEachPass: Warm).RequireClean();
        var refill = AllocationMeasurement.MeasureBytes(() => rebuilt = new byte[4096]).RequireClean();
        collect = true;
        // A full collection stops every test in the process, so this batch gets seven passes and no more.
        var samples = AllocationMeasurement.MeasureBytes(Read, beforeEachPass: Warm,
            retryBudget: ExpireAfterTwoExtraAttempts);

        Assert.Equal(0, clean);
        var disturbed = samples.ForGrowthBaseline();
        Assert.Equal(refill, disturbed);
        output.WriteLine($"Weak cache measured {clean} bytes when retained and {disturbed} bytes when rebuilt.");
        GC.KeepAlive(rebuilt);
    }

    [Fact]
    public void LargeAllocationGrowthFailsAgainstAnAgreeingDisturbedBaseline()
    {
        byte[]? held = null;
        var small = AllocationMeasurement.MeasureBytes(() =>
        {
            held = new byte[1024];
            GC.Collect(0);
        }).ForGrowthBaseline();
        var large = AllocationMeasurement.MeasureBytes(() => held = new byte[4096]);

        Assert.Contains("Allocation budget exceeded",
            Assert.Throws<InvalidOperationException>(() => large.AtMost(small * 2)).Message);
        GC.KeepAlive(held);
    }

    [Fact]
    public void AnAsyncVoidBatchIsRefusedBeforeItStarts()
    {
        Action run = static async () => await Task.Yield();
        Assert.Throws<ArgumentException>(() => AllocationMeasurement.MinimumBytes(run));
        Assert.Throws<ArgumentException>(() => AllocationMeasurement.MinimumBytes(static () => { }, run));
    }

    [Fact]
    public void ATaskReturningBatchIsRefusedBeforeItStarts()
    {
        var started = false;
        Func<Task> run = async () =>
        {
            started = true;
            await Task.Yield();
        };
        Assert.Throws<ArgumentException>(() => AllocationMeasurement.MinimumBytes(run));
        Assert.Throws<ArgumentException>(() => AllocationMeasurement.MeasureBytes(run));
        Assert.False(started);
    }
}
