using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: the original or the copy observes its own death.
internal sealed partial class DiesWithLifeResultDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, each opponent loses [1-9][0-9]* life\. You gain life equal to the life lost this way\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
