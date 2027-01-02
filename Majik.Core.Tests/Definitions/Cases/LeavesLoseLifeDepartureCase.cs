using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a. The printed self-departure fires for any way the permanent leaves.
internal sealed partial class LeavesLoseLifeDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) leaves the battlefield, (?:you lose [1-9][0-9]* life|target opponent loses life equal to its power)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? new DepartureFirings(1, 1, 1) : null;
}
