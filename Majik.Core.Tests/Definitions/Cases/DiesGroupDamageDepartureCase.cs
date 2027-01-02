using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4: the original and its token copy each fire once when they die.
internal sealed partial class DiesGroupDamageDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, (?:flip a coin\. If you lose the flip, )?it deals [1-9][0-9]* damage to each (?:nonlegendary )?creature(?: without flying)?(?: and each player)?\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
