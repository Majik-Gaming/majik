using System.Diagnostics;
using System.Runtime.CompilerServices;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.FullGameGate;

/// <summary>A bot answers a question it has no policy for with the default and a warning, so that no
/// game stops. In this project's tests the warning is a failure, so the gap is seen: a gate game records
/// it as a signature and plays on, as the client's game would.</summary>
internal static class BotPolicyGapInitializer
{
#pragma warning disable CA2255 // a test assembly: the initializer is the point
    [ModuleInitializer]
    internal static void Initialize() => Trace.Listeners.Add(new PolicyGapListener());
#pragma warning restore CA2255

    private sealed class PolicyGapListener : TraceListener
    {
        public override void Write(string? message) => Refuse(message);

        public override void WriteLine(string? message) => Refuse(message);

        private static void Refuse(string? message)
        {
            if (message?.Contains(EntryDecisionPolicy.NoPolicyMarker, StringComparison.Ordinal) == true
                && !FullGameGateRunner.TryRecordPolicyGap(message))
                throw new InvalidOperationException(message);
        }
    }
}
