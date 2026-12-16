namespace Majik.TestSupport;

public static class AllocationMeasurement
{
    /// <summary>Warm up a synchronous, repeatable batch, then return the smallest allocation
    /// delta across five passes on the calling thread. A one-off allocation can spoil one
    /// pass, while an allocation on every call appears in every pass.</summary>
    public static long MinimumBytes(Action runBatch)
    {
        runBatch();
        var minimum = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            runBatch();
            minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return minimum;
    }
}
