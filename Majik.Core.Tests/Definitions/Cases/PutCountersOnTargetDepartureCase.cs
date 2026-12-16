using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// "When this creature dies, put a counter on target creature" and "When this creature enters or dies, ...": the dying half
// looks back at its source, so the printed card and its token copy each fire once when it is put into a graveyard, however
// it got there, and not when it is exiled (CR 603.6c, 603.10a, 700.4, 111.7).
internal sealed partial class PutCountersOnTargetDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) (?:enters or )?dies, put (?:a|an|two|three|four|five) [^,.]+ counters? on [^.]+\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
