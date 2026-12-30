using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4. The game uses the source as it was just before its death.
// An optional payment in the effect happens on resolution.
internal sealed partial class DiesReturnOrDrainDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) dies, (?:return it to its owner's hand|it deals [1-9][0-9]* damage to each opponent and you gain [1-9][0-9]* life)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DiesReturnOrDrain();

    [GeneratedRegex(@"^Whenever (?<self>.+?) or another [^,.]+ you control dies, you may pay (?:\{[^}]+\})+\. If you do, target player loses [1-9][0-9]* life and you gain [1-9][0-9]* life\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DiesOrAnotherPaidDrain();

    internal override DepartureFirings? Match(string face, string line)
    {
        var match = DiesReturnOrDrain().Match(line);
        if (!match.Success) match = DiesOrAnotherPaidDrain().Match(line);
        return match.Success && DepartureText.NamesSelf(face, match.Groups["self"].Value) ? DepartureFirings.Dies : null;
    }
}
