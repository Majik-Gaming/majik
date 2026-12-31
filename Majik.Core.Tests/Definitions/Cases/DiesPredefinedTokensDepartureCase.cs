using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// "Investigate" or a named token on a self-death line: the trigger looks back at its source (CR 111.10, 603.6c, 603.10a, 700.4).
internal sealed partial class DiesPredefinedTokensDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^(?:When (?<self>.+?) (?:enters or )?dies|Whenever (?<self>.+?) or another nontoken [\p{L} ]+ you control dies), (?:investigate|create (?:a|two|three|four) (?:tapped )?[A-Z][a-z]+ tokens?)\.(?: \([^)]*\))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
