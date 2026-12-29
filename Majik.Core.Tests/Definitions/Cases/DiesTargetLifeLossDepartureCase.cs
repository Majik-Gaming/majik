using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: the death of the original or its copy fires once.
internal sealed partial class DiesTargetLifeLossDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, target (?:player|opponent) loses [1-9][0-9]* life\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
