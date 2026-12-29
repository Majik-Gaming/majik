using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>CR 603.6c, 603.10a, 700.4. A death trigger that tells its controller to amass sees its own object die.</summary>
internal sealed partial class DiesAmassDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (?<self>.+?)(?: or another creature you control with power [0-9]+ or greater)? dies, amass [A-Z][a-z]+s [0-9]+\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When", StringComparison.Ordinal)
        && Line().Match(LineText.Bare(line)) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
