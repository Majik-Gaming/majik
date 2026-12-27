using Majik.TestSupport;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>
/// Signatures whose cast or activation changed nothing in a gate game
/// (<see cref="NoChangeDetector"/>), each with a category and reason
/// (<see cref="NoChangeEntry"/>). The gate fails on a signature not listed here
/// (a new card that does nothing when the bot uses it). A listed one that no
/// longer occurs produces a warning. A closed or unreadable tracking item for
/// that entry fails a strict run. Main pushes list vanished entries in the gate
/// summary and artifact (#4199, <see cref="GateAllowListPolicy"/>).
///
/// <para>The entries are <c>nochange-allow-list.tsv</c> (#5828), one line each.
/// Regenerate it with one command (Release, as CI runs the gate):
/// <c>MAJIK_UPDATE_NOCHANGE_ALLOWLIST=1 dotnet test Majik.Bot.Tests -c Release --filter "Category=FullGameGate"</c>.
/// The gate then rewrites the file (<see cref="NoChangeAllowListFile"/>):
/// entries still seen keep their category and reason, new ones are written as
/// <c>Undiagnosed</c> (#3661) and ones no longer seen are dropped. Edit the
/// category and reason of new entries by hand afterwards.</para>
/// </summary>
public static class NoChangeAllowList
{
    public static readonly IReadOnlyDictionary<string, NoChangeEntry> Entries =
        NoChangeAllowListFile.Parse(ExceptionList.Rows(NoChangeAllowListFile.List, columns: 4));
}
