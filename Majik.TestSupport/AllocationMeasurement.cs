namespace Majik.TestSupport;

public static class AllocationMeasurement
{
    /// <summary>Warm up a synchronous, repeatable batch, then return the smallest allocation
    /// delta across five passes on the calling thread. A one-off allocation can spoil one
    /// pass, while an allocation on every call appears in every pass.
    /// The smallest pass hides an allocation that happens less than once per batch, so repeat the
    /// operation many times in <paramref name="runBatch"/>. A test of the first call after a change
    /// passes the change as <paramref name="beforeEachPass"/>, which is not measured.</summary>
    public static long MinimumBytes(Action runBatch, Action? beforeEachPass = null)
    {
        beforeEachPass?.Invoke();
        runBatch();
        var minimum = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            beforeEachPass?.Invoke();
            var before = GC.GetAllocatedBytesForCurrentThread();
            runBatch();
            minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return minimum;
    }
}
