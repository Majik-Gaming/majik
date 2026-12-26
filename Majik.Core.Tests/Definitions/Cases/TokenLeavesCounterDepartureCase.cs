namespace Majik.Core.Tests.Definitions.Cases;

// A token copy of the watcher is itself a creature token, so its own departure is one it sees, wherever it goes
// (CR 603.6c, 603.10a).
internal sealed class TokenLeavesCounterDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line) =>
        line == "Whenever a creature token leaves the battlefield, put a +1/+1 counter on this creature."
            ? new DepartureFirings(1, 1, 1)
            : null;
}
