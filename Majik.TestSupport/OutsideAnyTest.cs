namespace Majik.TestSupport;

/// <summary>
/// #6414 — work that is no test's: the build of data the tests of a process share
/// (the pool built as cards, say). Whichever test touches such data first pays for
/// the build, but must not be charged with what it reports: the contained faults
/// of those cards belong to no test (<c>EngineDiagnostics.Collect</c> follows the
/// async flow).
/// <para>
/// The work runs on the calling thread in the execution context of a new thread,
/// which holds no test's values, and with no synchronization context. Suppressing
/// the flow around <c>Task.Run</c> does not do this: a caller that blocks on the
/// task may run it itself, and it then sees everything the caller's flow holds.
/// </para>
/// </summary>
public static class OutsideAnyTest
{
    private static readonly Lazy<ExecutionContext> Clean = new(CaptureClean);

    /// <summary>Runs <paramref name="work"/>; what it throws reaches the caller.</summary>
    public static T Run<T>(Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        T result = default!;
        var callers = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try { ExecutionContext.Run(Clean.Value, _ => result = work(), null); }
        finally { SynchronizationContext.SetSynchronizationContext(callers); }
        return result;
    }

    /// <inheritdoc cref="Run{T}"/>
    public static void Run(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        Run(() =>
        {
            work();
            return true;
        });
    }

    private static ExecutionContext CaptureClean()
    {
        ExecutionContext? clean = null;
        var thread = new Thread(() => clean = ExecutionContext.Capture());
        thread.UnsafeStart();
        thread.Join();
        return clean ?? throw new InvalidOperationException("A new thread has no execution context.");
    }
}
