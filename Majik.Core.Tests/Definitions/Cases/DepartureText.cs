using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// Read the printed trigger's subject and event (CR 603.6c, 603.10a, 700.4).
// A reference to a different object or a sacrifice cost does not name this face's departure.
internal static partial class DepartureText
{
    [GeneratedRegex(@"^When(?:ever)? (?:you sacrifice (?<self>.+?)[,.]|(?<self>.+?) (?:dies|leaves the battlefield|is (?:put into (?:a|your|its owner's) graveyard|exiled|sacrificed))\b)", RegexOptions.CultureInvariant)]
    private static partial Regex SelfDeparture();

    internal static bool IsSelfDeparture(string face, string line) =>
        (line.StartsWith("When", StringComparison.Ordinal) && SelfDeparture().Match(line) is { Success: true } match && NamesSelf(face, match.Groups["self"].Value))
        || line.StartsWith("Soulshift ", StringComparison.Ordinal);

    internal static bool IsUnconditionalSelfLeave(string face, string line)
    {
        const string leaves = " leaves the battlefield, ";
        var start = line.StartsWith("When ", StringComparison.Ordinal) ? "When ".Length
            : line.StartsWith("Whenever ", StringComparison.Ordinal) ? "Whenever ".Length : 0;
        var at = line.IndexOf(leaves, StringComparison.Ordinal);
        return start > 0 && at > start && NamesSelf(face, line[start..at])
            && !line.AsSpan(at + leaves.Length).StartsWith("if ", StringComparison.Ordinal);
    }

    internal static bool NamesSelf(string face, string subject)
    {
        if (subject.StartsWith("this ", StringComparison.Ordinal) && !subject.AsSpan(5).Contains(' ')) return true;
        if (subject == face) return true;
        return face.IndexOf(',') is var comma && comma >= 0 && subject.AsSpan().SequenceEqual(face.AsSpan(0, comma));
    }
}
