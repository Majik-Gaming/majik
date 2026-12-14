using Majik.TestSupport;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// The invariant violations known today, each with the item that tracks it
/// (#4465), kept in <c>invariant-allow-list.tsv</c> (#5828). Shrink-only: a fix removes its entries; a violation not listed here
/// is new, and is fixed or filed, not added. Report-only for now, so neither a
/// new key nor a vanished one fails a run.
/// </summary>
public static class InvariantAllowList
{
    private static readonly IReadOnlyList<string[]> Rows = ExceptionList.OfLists(
        ExceptionList.Rows("Majik.Bot.Tests/Invariants/invariant-allow-list.tsv", columns: 3, keyColumns: 2),
        nameof(Gate), nameof(SoakOnly));

    /// <summary>Keys the full-game gate's games produce; the gate names one that
    /// no longer occurs.</summary>
    public static readonly IReadOnlyDictionary<string, int> Gate = Of("Gate");

    /// <summary>Keys only the longer chaos soak reaches. The gate does not
    /// expect them.</summary>
    public static readonly IReadOnlyDictionary<string, int> SoakOnly = Of("SoakOnly");

    private static IReadOnlyDictionary<string, int> Of(string list) =>
        Rows.Where(r => r[0] == list)
            .ToDictionary(r => r[1], r => ExceptionList.Number(r[2]), StringComparer.Ordinal);

    public static bool TryGetIssue(string key, out int issue) =>
        Gate.TryGetValue(key, out issue) || SoakOnly.TryGetValue(key, out issue);
}
