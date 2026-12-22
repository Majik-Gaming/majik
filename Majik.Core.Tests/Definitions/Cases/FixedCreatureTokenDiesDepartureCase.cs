using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// A printed self-death trigger looks back at the same object (CR 603.6c, 603.10a, 700.4). A token's quoted ability
// ends the line with its full stop inside the quote (CR 111.3).
internal sealed partial class FixedCreatureTokenDiesDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (.+) dies, create (a|two) [0-9]+/[1-9][0-9]* (?:white|blue|black|red|green) [A-Z][a-zA-Z-]* creature token(s)?(?: with flying)?(?:\.| (?:with|and) ""[^""]*\."")$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        if (!line.StartsWith("When", StringComparison.Ordinal) || Line().Match(line) is not { Success: true } match)
            return null;
        return DepartureText.NamesSelf(face, match.Groups[1].Value) && (match.Groups[2].Value == "two") == match.Groups[3].Success
            ? DepartureFirings.Dies : null;
    }
}
