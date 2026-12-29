using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// The printed trigger looks back at its source (CR 603.6c, 603.10a, 700.4).
internal sealed partial class DiesDrawDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, draw (?:a card|two cards|three cards)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    [GeneratedRegex(@"^Whenever (?<self>.+?) or another [^,.]+ you control dies, you draw (?:a card|two cards|three cards) and you lose [1-9][0-9]* life\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DrawAndLoseLife();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            || line.StartsWith("Whenever ", StringComparison.Ordinal)
            && DrawAndLoseLife().Match(line) is { Success: true } group && DepartureText.NamesSelf(face, group.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
