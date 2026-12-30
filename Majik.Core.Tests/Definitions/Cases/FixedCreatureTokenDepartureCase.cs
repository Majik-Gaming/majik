using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// A printed self-departure trigger looks back at the same object (CR 603.6c, 603.10a, 700.4). A token's quoted ability
// ends the line with its full stop inside the quote (CR 111.3).
internal sealed partial class FixedCreatureTokenDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (.+) (?<event>dies|leaves the battlefield), create (?:(?<count>a|two|three|four|five|six|seven|eight|nine|ten)|[A-Z][A-Za-z0-9'’., -]*, a legendary) [0-9]+/[1-9][0-9]* (?:colorless|(?:white|blue|black|red|green)(?: and (?:white|blue|black|red|green))?) (?:[A-Z][a-zA-Z-]* )+(?:(?:artifact|enchantment) )?creature token(?<plural>s)?(?: with [a-z][a-z, 0-9]*)?(?:\.|(?: (?:with|and)|\. (?:It has|They have)) ""[^""]*\.'?"")(?: \([^)]*\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        // Worldspine Wurm is named whole in EarlierDepartures: its other departure line has no rule.
        if (face == "Worldspine Wurm") return null;
        if (!line.StartsWith("When", StringComparison.Ordinal) || Line().Match(line) is not { Success: true } match)
            return null;
        var plural = match.Groups["count"] is { Success: true, Value: not "a" };
        var source = match.Groups[1].Value;
        if (!DepartureText.NamesSelf(face, source) || plural != match.Groups["plural"].Success)
            return null;
        if (match.Groups["event"].Value == "dies") return DepartureFirings.Dies;
        // The Aura wording has its own proof; older creature leave triggers have their own departure cases.
        return source == "this Aura" ? new(1, 1, 1) : null;
    }
}
