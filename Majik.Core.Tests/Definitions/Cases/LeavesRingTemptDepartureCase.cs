using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a. The self-departure trigger looks back regardless of destination.
internal sealed partial class LeavesRingTemptDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) leaves the battlefield, the Ring tempts you\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? new DepartureFirings(1, 1, 1) : null;
}
