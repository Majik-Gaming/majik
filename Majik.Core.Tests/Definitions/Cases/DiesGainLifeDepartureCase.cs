using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// A self-death life gain looks back at its source (CR 603.6c, 603.10a, 700.4).
internal sealed partial class DiesGainLifeDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (.+?)(?: or another creature you control with power [1-9][0-9]* or greater)? dies, you (?:may )?gain [1-9][0-9]* life\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
