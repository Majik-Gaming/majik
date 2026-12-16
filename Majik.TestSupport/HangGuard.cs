namespace Majik.TestSupport;

/// <summary>
/// The bound on a test's wait for a game, a prompt or a task (#5136, #5219).
/// The test waits for the thing itself; this only stops a hung one from hanging
/// the run. A loaded machine makes a game slow, not stuck, so the length is one
/// no healthy game gets near. The work bounds a test (turns, prompts, search
/// iterations); the clock only ends a hang (#5190).
/// </summary>
public static class HangGuard
{
    /// <summary>The bound in milliseconds, for an attribute such as
    /// <c>[Fact(Timeout = HangGuard.BoundMilliseconds)]</c>, which takes a constant.</summary>
    public const int BoundMilliseconds = 300_000;

    public static readonly TimeSpan Bound = TimeSpan.FromMilliseconds(BoundMilliseconds);

    /// <summary>What a hung wait was for, and the thread pool it had: a starved
    /// pool and a signal that never comes read differently (#6016).</summary>
    public static TimeoutException Hung(string waitedFor) => new(
        $"Waited {Bound} for {waitedFor}. Thread pool: {ThreadPool.ThreadCount} threads, "
        + $"{ThreadPool.PendingWorkItemCount} work items pending.");
}
