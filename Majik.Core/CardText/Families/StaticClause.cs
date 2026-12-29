using System.Text.RegularExpressions;

namespace Majik.Core.CardText.Families;

/// <summary>Reversible clause syntax shared by the static families. Family citations remain their own.</summary>
internal static partial class StaticClause
{
    internal const string WordDash = " — ";
    internal const string DuringYourTurn = "During your turn, ";
    private const string DuringOtherTurns = "During turns other than yours, ";
    private static readonly string[] TurnPrefixes = [DuringYourTurn, DuringOtherTurns];
    private const string AsLongAs = "As long as ";
    private const string Between = " as long as ";

    internal enum Placement { First, Last, During }

    internal readonly record struct Guard(Placement Placement, string Words)
    {
        internal string Print(string body, string stop) => Placement switch
        {
            Placement.First => $"{AsLongAs}{Words}, {body}{stop}",
            Placement.Last => $"{body}{Between}{Words}.",
            _ => $"{SliceInfo.Sentence(Words)}, {body}{stop}",
        };
    }

    [GeneratedRegex(@"^(?<word>[A-Z][A-Za-z0-9' -]*) — ", RegexOptions.CultureInvariant)]
    private static partial Regex AbilityWord();

    internal static bool MayHaveGuard(string text) =>
        text.Contains("as long as ", StringComparison.OrdinalIgnoreCase)
        || text.Contains(DuringYourTurn, StringComparison.Ordinal)
        || text.Contains(DuringOtherTurns, StringComparison.Ordinal);

    internal static string? Label(string text) =>
        AbilityWord().Match(text) is { Success: true } label ? label.Groups["word"].Value : null;

    internal static string WithLabel(string line, string? label) => label is null ? line : label + WordDash + line;

    internal static IEnumerable<(Guard Guard, string Body)> SplitGuard(string line)
    {
        if (line.StartsWith(AsLongAs, StringComparison.Ordinal))
        {
            // The current name or the condition can include a comma. The caller judges the entire candidate.
            for (var at = line.IndexOf(", ", StringComparison.Ordinal); at >= AsLongAs.Length;
                 at = line.IndexOf(", ", at + 2, StringComparison.Ordinal))
                yield return (new(Placement.First, line[AsLongAs.Length..at]), line[(at + 2)..]);
            yield break;
        }
        foreach (var prefix in TurnPrefixes)
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                yield return (new(Placement.During, SliceInfo.Lower(prefix[..^2])), line[prefix.Length..]);
                yield break;
            }
        if (!line.EndsWith('.')) yield break;
        for (var at = line.LastIndexOf(Between, StringComparison.Ordinal); at > 0;
             at = line.LastIndexOf(Between, at - 1, StringComparison.Ordinal))
        {
            var body = line[..at];
            yield return (new(Placement.Last, line[(at + Between.Length)..^1]), body.EndsWith('"') ? body : body + ".");
        }
    }
}
