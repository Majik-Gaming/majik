using System.Runtime.CompilerServices;

namespace Majik.TestSupport;

public static class AllocationMeasurement
{
    /// <summary>Warm up a synchronous, repeatable batch on the calling thread, then return
    /// the smallest allocation delta from up to five passes without a garbage collection.
    /// Repeat the operation many times in <paramref name="runBatch"/> to expose allocations
    /// that happen less than once per call. <paramref name="beforeEachPass"/> can reset the
    /// input before each pass. Its bytes are excluded.</summary>
    public static long MinimumBytes(Action runBatch, Action? beforeEachPass = null)
    {
        RequireSynchronous(runBatch);
        return Minimum(() => Read(runBatch), static bytes => bytes, beforeEachPass);
    }

    /// <summary>Refuse task-returning callbacks before they can start work off the calling thread.</summary>
    public static long MinimumBytes(Func<Task> runBatch, Action? beforeEachPass = null) =>
        throw new ArgumentException("Allocation measurement requires a synchronous batch on the calling thread.", nameof(runBatch));

    /// <summary>Warm weak caches inside the collection window, then measure the batch.
    /// The warm-up's allocations are excluded, but a collection during it invalidates the pass.</summary>
    public static long MinimumWarmBytes(Action runBatch, Action warmEachPass)
    {
        RequireSynchronous(runBatch);
        RequireSynchronous(warmEachPass);
        return Minimum(() => Read(runBatch), static bytes => bytes, beforeEachPass: null, warmEachPass);
    }

    /// <summary>Measure a change and its baseline within the same collection-free pass.
    /// Keep the pair with the smallest combined allocation.</summary>
    public static (long Baseline, long Candidate) MinimumPairedBytes(
        Action baseline, Action candidate, Action? beforeEachPass = null, Action? beforeCandidate = null)
    {
        RequireSynchronous(baseline);
        RequireSynchronous(candidate);
        if (beforeCandidate is not null)
            RequireSynchronous(beforeCandidate);

        return Minimum(() =>
        {
            var control = Read(baseline);
            beforeCandidate?.Invoke();
            return (control, Read(candidate));
        }, static pair => pair.Item1 + pair.Item2, beforeEachPass);
    }

    private static long Read(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static T Minimum<T>(Func<T> measure, Func<T, long> bytes, Action? beforeEachPass, Action? warmEachPass = null)
    {
        if (beforeEachPass is not null)
            RequireSynchronous(beforeEachPass);

        beforeEachPass?.Invoke();
        warmEachPass?.Invoke();
        _ = measure();
        const int wantedPasses = 5;
        const int maxAttempts = 128;
        var accepted = 0;
        var minimum = long.MaxValue;
        var best = default(T)!;
        var exerciseRetry = Environment.GetEnvironmentVariable("MAJIK_ALLOCATION_PRESSURE") == "1";
        for (var attempt = 0; attempt < maxAttempts && accepted < wantedPasses; attempt++)
        {
            beforeEachPass?.Invoke();
            var collections = GC.CollectionCount(0);
            warmEachPass?.Invoke();
            // The hosted pressure run puts one collection inside each measurement window.
            // Synchronize the worker with the attempt so it cannot miss a short sample.
            var pressure = exerciseRetry && attempt == 0 ? StartCollection() : null;
            T sample;
            try
            {
                sample = measure();
            }
            finally
            {
                pressure?.Join();
            }
            if (GC.CollectionCount(0) != collections)
                continue;

            accepted++;
            var total = bytes(sample);
            if (total < minimum)
            {
                minimum = total;
                best = sample;
            }
        }

        return accepted > 0 ? best : throw new InvalidOperationException(
            $"Allocation not measured: {accepted} of {wantedPasses} clean passes after {maxAttempts} attempts. "
            + $"Generation 0 was collected during all {maxAttempts} attempts.");
    }

    private static Thread StartCollection()
    {
        var worker = new Thread(static () =>
        {
            GC.KeepAlive(new byte[64 * 1024]);
            GC.Collect(0);
        });
        worker.Start();
        return worker;
    }

    private static void RequireSynchronous(Action action)
    {
        foreach (var callback in action.GetInvocationList())
            if (callback.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
                throw new ArgumentException("Allocation measurement requires a synchronous batch on the calling thread.");
    }
}
