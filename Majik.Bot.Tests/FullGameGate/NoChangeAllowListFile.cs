using System.Globalization;
using System.Text;
using Majik.TestSupport;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>Why a <see cref="NoChangeAllowList"/> entry is tolerated.</summary>
public enum NoChangeCategory
{
    /// <summary>An engine or bot defect, tracked by <see cref="NoChangeEntry.Issue"/>.</summary>
    Defect,
    /// <summary>Changing nothing is correct play (a sweeper with no creatures in
    /// play, a discard spell that finds nothing, a "you may" the bot declines).</summary>
    LegitimateNoOp,
    /// <summary>Not yet diagnosed (#3661).</summary>
    Undiagnosed,
}

/// <summary>One allow-listed no-change signature: its category, the issue for a
/// defect (or #3661 when undiagnosed) and a short reason.</summary>
public sealed record NoChangeEntry(NoChangeCategory Category, int? Issue, string Reason)
{
    public override string ToString() => Issue is { } i ? $"{Category} #{i}: {Reason}" : $"{Category}: {Reason}";
}

/// <summary>
/// Reads and writes <c>nochange-allow-list.tsv</c>: signature, category, issue
/// (<c>-</c> for none), reason. The writer takes the signatures a gate run saw
/// and keeps the category and reason of every entry that is still seen. A new
/// signature is written as undiagnosed (#3661); one no longer seen is dropped.
/// Used by <see cref="FullGameGateTests"/> when
/// <c>MAJIK_UPDATE_NOCHANGE_ALLOWLIST=1</c>.
/// </summary>
public static class NoChangeAllowListFile
{
    public const string UpdateVariable = "MAJIK_UPDATE_NOCHANGE_ALLOWLIST";

    public const string List = "Majik.Bot.Tests/FullGameGate/nochange-allow-list.tsv";

    public static bool UpdateRequested => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    public static string PathOnDisk => Path.Combine(Ratchet.RepoRoot(), List);

    public static void Write(IEnumerable<string> seen) =>
        File.WriteAllText(PathOnDisk, Render(File.ReadAllText(PathOnDisk), seen, NoChangeAllowList.Entries));

    public static IReadOnlyDictionary<string, NoChangeEntry> Parse(IEnumerable<string[]> rows) =>
        rows.ToDictionary(
            r => r[0],
            r => new NoChangeEntry(
                Enum.Parse<NoChangeCategory>(r[1]), r[2] == "-" ? null : ExceptionList.Number(r[2]), r[3]),
            StringComparer.Ordinal);

    /// <summary>The list with the comment lines of <paramref name="current"/>
    /// and one entry for each signature of <paramref name="seen"/>.</summary>
    public static string Render(
        string current, IEnumerable<string> seen, IReadOnlyDictionary<string, NoChangeEntry> existing)
    {
        var sb = new StringBuilder();
        foreach (var comment in current.ReplaceLineEndings("\n").Split('\n').TakeWhile(l => l.StartsWith('#')))
            sb.Append(comment).Append('\n');
        foreach (var key in seen.Distinct().OrderBy(k => k, StringComparer.Ordinal))
        {
            var e = existing.TryGetValue(key, out var known)
                ? known
                : new NoChangeEntry(NoChangeCategory.Undiagnosed, 3661, "not yet diagnosed");
            sb.Append(key).Append('\t').Append(e.Category).Append('\t')
                .Append(e.Issue is { } issue ? issue.ToString(CultureInfo.InvariantCulture) : "-").Append('\t')
                .Append(e.Reason).Append('\n');
        }

        return sb.ToString();
    }
}
