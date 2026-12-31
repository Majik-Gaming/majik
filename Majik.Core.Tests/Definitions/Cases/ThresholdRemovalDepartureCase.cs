using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: the source's death fires the removal trigger, including a death by sacrifice.
internal sealed partial class ThresholdRemovalDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, destroy target creature an opponent controls with power [0-9]+ or less\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
