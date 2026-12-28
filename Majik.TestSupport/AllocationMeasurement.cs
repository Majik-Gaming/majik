using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Majik.Core.Tests")]

namespace Majik.TestSupport;

public static class AllocationMeasurement
{
    private const int WantedPasses = 5;
    private const int MaxAttempts = 128;
    private const long SmallBatchBytes = 1024 * 1024;
    private static readonly TimeSpan TimeBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SmallBatchTimeBudget = TimeSpan.FromSeconds(60);
    private static readonly object FallbackLogLock = new();

    /// <summary>Observe process-wide allocations for a diagnostic that can cross threads.</summary>
    public static async Task<long> ObserveProcessBytesAsync(Func<Task> runBatch)
    {
        var before = GC.GetTotalAllocatedBytes(precise: true);
        await runBatch();
        return GC.GetTotalAllocatedBytes(precise: true) - before;
    }

    public sealed class Samples(long? clean, long? disturbed, int attempts, bool disturbedAgrees = false)
    {
        private bool HasCleanSample => clean.HasValue;
        private bool HasBaseline => clean.HasValue || disturbedAgrees;
        private int Attempts => attempts;

        /// <summary>The best observation for diagnostics without an assertion.</summary>
        public long ObservedBytes => clean ?? disturbed ?? throw NotMeasured(attempts, disturbed, null);

        /// <summary>Combine independent batches without losing their clean-sample status.</summary>
        public static Samples Sum(IEnumerable<Samples> batches)
        {
            long total = 0;
            var allClean = true;
            var allHaveBaselines = true;
            var attempts = 0;
            foreach (var batch in batches)
            {
                total += batch.ObservedBytes;
                allClean &= batch.HasCleanSample;
                allHaveBaselines &= batch.HasBaseline;
                attempts += batch.Attempts;
            }
            return allClean ? new Samples(total, null, attempts) : new Samples(null, total, attempts, allHaveBaselines);
        }

        /// <summary>Require a result from a collection-free window.</summary>
        public long RequireClean(string? context = null) =>
            clean ?? throw NotMeasured(attempts, disturbed, context);

        /// <summary>Use a clean growth baseline or the minimum of agreeing disturbed samples.</summary>
        public long ForGrowthBaseline(string? context = null, [CallerMemberName] string test = "")
        {
            if (clean is long bytes)
                return bytes;
            if (!disturbedAgrees || disturbed is not long baseline)
                throw NotMeasured(attempts, disturbed, context);

            LogFallback("Disturbed baseline", test, context);
            return baseline;
        }

        /// <summary>A disturbed sample can prove an upper bound when it already meets the budget.</summary>
        public long AtMost(long budget, string? context = null, [CallerMemberName] string test = "")
        {
            if (clean is long bytes)
            {
                if (bytes > budget)
                    throw new InvalidOperationException(
                        $"Allocation budget exceeded: {bytes:N0} bytes measured, limit {budget:N0} bytes. {context}");
                return bytes;
            }

            if (disturbed is not long upperBound || upperBound > budget)
                throw NotMeasured(attempts, disturbed, $"{context} Limit {budget:N0} bytes.");

            LogFallback("Disturbed upper bound", test, context);
            return upperBound;
        }
    }

    /// <summary>Warm up a synchronous, repeatable batch on the calling thread, then return
    /// the smallest clean allocation, or an agreeing disturbed baseline.
    /// Repeat the operation many times in <paramref name="runBatch"/> to expose allocations
    /// that happen less than once per call. <paramref name="beforeEachPass"/> can reset the
    /// input before each pass. Its bytes are excluded.</summary>
    public static long MinimumBytes(Action runBatch, Action? beforeEachPass = null) =>
        MeasureBytes(runBatch, beforeEachPass).ForGrowthBaseline(test: runBatch.Method.Name);

    /// <summary>Measure a synchronous batch and keep the best clean and disturbed samples.</summary>
    public static Samples MeasureBytes(Action runBatch, Action? beforeEachPass = null) =>
        MeasureBytes(runBatch, beforeEachPass, Benchmark.RetryBudget);

    internal static Samples MeasureBytes(Action runBatch, Action? beforeEachPass,
        Func<TimeSpan, Func<bool>> retryBudget)
    {
        RequireSynchronous(runBatch);
        var (clean, disturbed, attempts, agrees) = Minimum(() => Read(runBatch), static bytes => bytes,
            beforeEachPass, runBatch.Method.Name, retryBudget);
        return new Samples(clean, disturbed, attempts, agrees);
    }

    /// <summary>Refuse task-returning callbacks before they can start work off the calling thread.</summary>
    public static long MinimumBytes(Func<Task> runBatch, Action? beforeEachPass = null) =>
        throw new ArgumentException("Allocation measurement requires a synchronous batch on the calling thread.", nameof(runBatch));

    public static Samples MeasureBytes(Func<Task> runBatch, Action? beforeEachPass = null) =>
        throw new ArgumentException("Allocation measurement requires a synchronous batch on the calling thread.", nameof(runBatch));

    /// <summary>Warm weak caches inside the collection window, then measure the batch.
    /// The warm-up's allocations are excluded, but a collection during it invalidates the pass.</summary>
    public static long MinimumWarmBytes(Action runBatch, Action warmEachPass) =>
        MeasureWarmBytes(runBatch, warmEachPass).RequireClean();

    public static Samples MeasureWarmBytes(Action runBatch, Action warmEachPass) =>
        MeasureWarmBytes(runBatch, warmEachPass, Benchmark.RetryBudget);

    internal static Samples MeasureWarmBytes(Action runBatch, Action warmEachPass, Func<TimeSpan, Func<bool>> retryBudget)
    {
        RequireSynchronous(runBatch);
        RequireSynchronous(warmEachPass);
        var (clean, disturbed, attempts, agrees) = Minimum(() => Read(runBatch), static bytes => bytes,
            beforeEachPass: null, runBatch.Method.Name, retryBudget, warmEachPass);
        return new Samples(clean, disturbed, attempts, agrees);
    }

    /// <summary>Measure a change and its baseline within the same collection-free pass, and keep the pair with the
    /// smallest combined allocation. A pair that never runs without a collection is measured one side at a time under
    /// the rule every other measurement follows: assert with <c>ForGrowthBaseline</c> on the baseline and
    /// <c>AtMost</c> on the candidate.</summary>
    public static (Samples Baseline, Samples Candidate) MeasurePairedBytes(
        Action baseline, Action candidate, Action? beforeEachPass = null, Action? beforeCandidate = null) =>
        MeasurePairedBytes(baseline, candidate, beforeEachPass, beforeCandidate, Benchmark.RetryBudget);

    internal static (Samples Baseline, Samples Candidate) MeasurePairedBytes(
        Action baseline, Action candidate, Action? beforeEachPass, Action? beforeCandidate,
        Func<TimeSpan, Func<bool>> retryBudget)
    {
        RequireSynchronous(baseline);
        RequireSynchronous(candidate);
        if (beforeCandidate is not null)
            RequireSynchronous(beforeCandidate);

        var (clean, _, attempts, _) = Minimum(() =>
        {
            var control = Read(baseline);
            beforeCandidate?.Invoke();
            return (control, Read(candidate));
        }, static pair => pair.Item1 + pair.Item2, beforeEachPass, baseline.Method.Name, retryBudget);
        if (clean is var (without, with))
            return (new Samples(without, null, attempts), new Samples(with, null, attempts));

        return (MeasureBytes(baseline, beforeEachPass, retryBudget), MeasureBytes(candidate, () =>
        {
            beforeEachPass?.Invoke();
            beforeCandidate?.Invoke();
        }, retryBudget));
    }

    private static long Read(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static (T? Clean, T? Disturbed, int Attempts, bool DisturbedAgrees) Minimum<T>(
        Func<T> measure, Func<T, long> bytes, Action? beforeEachPass, string label,
        Func<TimeSpan, Func<bool>> retryBudget, Action? warmEachPass = null) where T : struct
    {
        if (beforeEachPass is not null)
            RequireSynchronous(beforeEachPass);

        beforeEachPass?.Invoke();
        warmEachPass?.Invoke();
        _ = measure();
        var retryBudgetRemains = retryBudget(TimeBudget);
        var smallBatchBudgetRemains = retryBudget(SmallBatchTimeBudget);
        var attempts = 0;
        var accepted = 0;
        T? clean = null;
        T? disturbed = null;
        var smallestDisturbedWithWarmup = long.MaxValue;
        var smallestDisturbed = new long[WantedPasses];
        Array.Fill(smallestDisturbed, long.MaxValue);
        var exerciseRetry = Environment.GetEnvironmentVariable("MAJIK_ALLOCATION_PRESSURE") == "1";
        var timingPath = Environment.GetEnvironmentVariable("MAJIK_ALLOCATION_TIMING_OUT");
        var fastest = TimeSpan.MaxValue;
        do
        {
            beforeEachPass?.Invoke();
            var collections = GC.CollectionCount(0);
            var warmBytes = warmEachPass is null ? 0 : Read(warmEachPass);
            // The hosted pressure run puts one collection inside the first measurement window.
            // Synchronize the worker with the attempt so it cannot miss a short sample.
            var pressure = exerciseRetry && attempts == 0 ? StartCollection() : null;
            attempts++;
            T sample;
            try
            {
                var elapsed = timingPath is null ? null : Benchmark.StartSampleTimer();
                sample = measure();
                if (elapsed is not null)
                {
                    var duration = elapsed();
                    if (duration < fastest)
                        fastest = duration;
                }
            }
            finally
            {
                pressure?.Join();
            }
            if (GC.CollectionCount(0) == collections)
            {
                accepted++;
                if (clean is null || bytes(sample) < bytes(clean.Value))
                    clean = sample;
            }
            else
            {
                var amount = bytes(sample);
                smallestDisturbedWithWarmup = Math.Min(smallestDisturbedWithWarmup, amount + warmBytes);
                if (disturbed is null || amount < smallestDisturbed[0])
                    disturbed = sample;
                if (amount < smallestDisturbed[^1])
                {
                    smallestDisturbed[^1] = amount;
                    Array.Sort(smallestDisturbed);
                }
            }
        }
        while (accepted < WantedPasses && attempts < MaxAttempts
            && (attempts < WantedPasses || retryBudgetRemains()
                || (clean is null && smallestDisturbedWithWarmup < SmallBatchBytes && smallBatchBudgetRemains())));

        if (timingPath is not null && fastest < TimeSpan.MaxValue)
        {
            lock (FallbackLogLock)
                File.AppendAllText(timingPath, FormattableString.Invariant($"{fastest.TotalMilliseconds:F3}\t{label}{Environment.NewLine}"));
        }
        var agrees = smallestDisturbed[^1] != long.MaxValue
            && smallestDisturbed[^1] - smallestDisturbed[0] <= smallestDisturbed[0] / 50;
        return (clean, disturbed, attempts, agrees);
    }

    private static void LogFallback(string kind, string test, string? context)
    {
        if (Environment.GetEnvironmentVariable("MAJIK_ALLOCATION_FALLBACK_OUT") is not { Length: > 0 } path)
            return;

        lock (FallbackLogLock)
            File.AppendAllText(path, $"{kind}: {test}: {context}{Environment.NewLine}");
    }

    private static InvalidOperationException NotMeasured(int attempts, long? disturbed, string? context) =>
        new($"Allocation not measured: 0 of {WantedPasses} clean passes after {attempts} attempts. "
            + $"Smallest disturbed sample: {disturbed:N0} bytes. {context}");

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
