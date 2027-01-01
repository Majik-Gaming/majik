using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// A counter trigger that names its own death looks back at its source. The printed card and its token copy
// each fire once when it goes to the graveyard, including from a sacrifice (CR 603.6c, 603.10a, 700.4, 111.7).
internal sealed partial class PutCountersOnTargetDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^(?:When (?<self>.+?) (?:enters or )?dies|Whenever (?<self>.+?) or another creature you control dies), put (?:a|an|two|three|four|five) [^,.]+ counters? on [^.]+\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When", StringComparison.Ordinal)
        && Line().Match(LineSplitter.WithoutReminderText(line)) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
