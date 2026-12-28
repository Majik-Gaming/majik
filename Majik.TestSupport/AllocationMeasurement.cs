using System.Runtime.CompilerServices;

namespace Majik.TestSupport;

public static class AllocationMeasurement
{
    /// <summary>Warm up a synchronous, repeatable batch on the calling thread, then return
    /// the smallest allocation delta from up to five passes without a garbage collection.
    /// Repeat the operation many times in <paramref name="runBatch"/> to expose allocations
    /// that happen less than once per call. <paramref name="beforeEachPass"/> can reset the
    /// input or warm weak caches before each pass. Its bytes are excluded, but a collection
    /// during setup still invalidates the pass.</summary>
    public static long MinimumBytes(Action runBatch, Action? beforeEachPass = null)
    {
        RequireSynchronous(runBatch);
        if (beforeEachPass is not null)
            RequireSynchronous(beforeEachPass);

        beforeEachPass?.Invoke();
        runBatch();
        const int wantedPasses = 5;
        const int maxAttempts = 128;
        var accepted = 0;
        var minimum = long.MaxValue;
        for (var attempt = 0; attempt < maxAttempts && accepted < wantedPasses; attempt++)
        {
            var collections = GC.CollectionCount(0);
            beforeEachPass?.Invoke();
            var before = GC.GetAllocatedBytesForCurrentThread();
            runBatch();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (GC.CollectionCount(0) != collections)
                continue;

            accepted++;
            minimum = Math.Min(minimum, bytes);
        }

        return accepted > 0 ? minimum : throw new InvalidOperationException(
            $"Allocation not measured: {accepted} of {wantedPasses} clean passes after {maxAttempts} attempts. "
            + $"Generation 0 was collected during all {maxAttempts} attempts.");
    }

    private static void RequireSynchronous(Action action)
    {
        foreach (var callback in action.GetInvocationList())
            if (callback.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
                throw new ArgumentException("Allocation measurement requires a synchronous batch on the calling thread.");
    }
}
