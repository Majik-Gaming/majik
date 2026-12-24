using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// "When this creature dies, return target ... card from your graveyard": the trigger looks back at its source
// (CR 603.6c, 603.10a, 700.4).
internal sealed partial class DiesGraveyardReturnDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, (?:you may )?(?:return|put) [^.]*\bfrom your graveyard\b[^.]*\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
