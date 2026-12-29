using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// A printed self-death trigger looks back at the same object (CR 603.6c, 603.10a, 700.4). A token's quoted ability
// ends the line with its full stop inside the quote (CR 111.3).
internal sealed partial class FixedCreatureTokenDiesDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (.+) dies, create (?:(?<count>a|two|three|four|five|six|seven|eight|nine|ten)|[A-Z][A-Za-z0-9'’., -]*, a legendary) [0-9]+/[1-9][0-9]* (?:colorless|(?:white|blue|black|red|green)(?: and (?:white|blue|black|red|green))?) (?:[A-Z][a-zA-Z-]* )+(?:(?:artifact|enchantment) )?creature token(?<plural>s)?(?: with [a-z][a-z, 0-9]*)?(?:\.|(?: (?:with|and)|\. (?:It has|They have)) ""[^""]*\.'?"")(?: \([^)]*\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        // Worldspine Wurm is named whole in EarlierDepartures: its other departure line has no rule.
        if (face == "Worldspine Wurm") return null;
        if (!line.StartsWith("When", StringComparison.Ordinal) || Line().Match(line) is not { Success: true } match)
            return null;
        var plural = match.Groups["count"] is { Success: true, Value: not "a" };
        return DepartureText.NamesSelf(face, match.Groups[1].Value) && plural == match.Groups["plural"].Success
            ? DepartureFirings.Dies : null;
    }
}
