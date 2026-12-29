using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a. A self-death trigger fires whether or not its damage count will be positive.
internal sealed partial class CountedDamageDepartureCases : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, you may have (?:it|he|she) deal damage to any target equal to the number of [^.]+\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
