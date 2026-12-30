using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// The printed trigger looks back at its source (CR 603.6c, 603.10a, 700.4).
internal sealed partial class DiesAddManaDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, add (?:\{[WUBRGC]\})+\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
