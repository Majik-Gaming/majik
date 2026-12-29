using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4: the source's own death fires once, including as a sacrifice.
internal sealed partial class DiesTargetPlayerDamageDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, it deals [1-9][0-9]* damage to target player\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
