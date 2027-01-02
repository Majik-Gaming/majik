using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: the source's own death supplies its last power or toughness, even if it died by sacrifice.
internal sealed partial class DiesObjectAmountDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, (?:you gain life equal to its (?:power|toughness)|target player loses life equal to its power|it deals damage equal to its power to target creature an opponent controls|target creature an opponent controls gets -X/-X until end of turn, where X is this creature's power)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
