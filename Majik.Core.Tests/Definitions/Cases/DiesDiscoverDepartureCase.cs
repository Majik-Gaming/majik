using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 701.57: a copied source discovers after its own move to a graveyard.
internal sealed partial class DiesDiscoverDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) (?:dies|is put into a graveyard from the battlefield), (?:you may pay (?:\{(?:0|[1-9][0-9]*|[WUBRGC])\})+\. If you do, )?discover (?:0|[1-9][0-9]*)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Reads(face, line) ? DepartureFirings.Dies : null;

    internal static bool Reads(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal)
        && Line().Match(LineText.Bare(line)) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups["self"].Value);
}
