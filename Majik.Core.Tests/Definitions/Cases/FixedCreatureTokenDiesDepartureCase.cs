using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// A printed self-death trigger looks back at the same object (CR 603.6c, 603.10a, 700.4). A token's quoted ability
// ends the line with its full stop inside the quote (CR 111.3).
internal sealed partial class FixedCreatureTokenDiesDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (.+) dies, create (a|two|three|four|five|six|seven|eight|nine|ten) [0-9]+/[1-9][0-9]* (?:colorless|(?:white|blue|black|red|green)(?: and (?:white|blue|black|red|green))?) (?:[A-Z][a-zA-Z-]* )+(?:(?:artifact|enchantment) )?creature token(s)?(?: with [a-z][a-z, ]*)?(?:\.| (?:with|and) ""[^""]*\."")(?: \([^)]*\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        // Worldspine Wurm is named whole in EarlierDepartures: its other departure line has no rule.
        if (face == "Worldspine Wurm") return null;
        if (!line.StartsWith("When", StringComparison.Ordinal) || Line().Match(line) is not { Success: true } match)
            return null;
        return DepartureText.NamesSelf(face, match.Groups[1].Value) && (match.Groups[2].Value != "a") == match.Groups[3].Success
            ? DepartureFirings.Dies : null;
    }
}
