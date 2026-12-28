using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.TestSupportGuards;

public sealed class AllocationMeasurementTests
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACollectionDuringSetupOrMeasurementDiscardsThePass(bool collectInSetup)
    {
        var pass = 0;
        byte[]? allocation = null;
        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            if (pass == 2)
            {
                if (!collectInSetup) GC.Collect(0);
                return;
            }
            allocation = new byte[1];
        }, beforeEachPass: () =>
        {
            if (++pass == 2 && collectInSetup) GC.Collect(0);
        });

        GC.KeepAlive(allocation);
        Assert.True(bytes > 0);
        Assert.True(pass >= 7, $"Expected a retry after a collection, ran {pass} passes.");
    }

    [Fact]
    public void IfEveryPassCollectsTheMeasurementReportsTheAttemptCount()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => AllocationMeasurement.MinimumBytes(() => GC.Collect(0)));

        Assert.Contains("Allocation not measured: 0 of 5 clean passes after 128 attempts", error.Message);
    }

    [Fact]
    public void AnAsyncVoidBatchIsRefusedBeforeItStarts()
    {
        Action run = static async () => await Task.Yield();
        Assert.Throws<ArgumentException>(() => AllocationMeasurement.MinimumBytes(run));
        Assert.Throws<ArgumentException>(() => AllocationMeasurement.MinimumBytes(static () => { }, run));
    }
}
