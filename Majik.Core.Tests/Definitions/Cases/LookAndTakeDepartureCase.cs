using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: the instruction is controlled by the source's last battlefield controller.
internal sealed partial class LookAndTakeDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, look at the top (?:two|three|four|five|six|seven|eight|nine|ten) cards of your library\. "
        + @"(?:You may reveal an? [\p{L}, ]+ card from among them and put (?:it|that card) into your hand\. "
        + @"(?:Then put|Put) the rest on the bottom of your library in (?:a random|any) order"
        + @"|Put one of them into your hand and (?:the rest|the other) into your graveyard)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
