using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a. The departure half fires for every way the permanent leaves.
internal sealed partial class EntersOrLeavesDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) enters or leaves the battlefield, ", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? new DepartureFirings(1, 1, 1) : null;
}
