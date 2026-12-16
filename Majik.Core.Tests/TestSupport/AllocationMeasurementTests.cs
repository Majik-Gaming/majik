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
}
