using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// "When this creature dies" or "When this permanent is put into a graveyard from the battlefield, you may pay {mana}. If
// you do, ..." (CR 118.12, 603.6c, 603.10a, 700.4): the trigger looks back at its source, sacrificed or destroyed, and
// never at an exile.
internal sealed partial class MayPayDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) (?:dies|is put into a graveyard from the battlefield), you may pay (?:\{[^}]+\})+\. If you do, [^.]+\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Reads(face, line) ? DepartureFirings.Dies : null;

    internal static bool Reads(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value);
}
