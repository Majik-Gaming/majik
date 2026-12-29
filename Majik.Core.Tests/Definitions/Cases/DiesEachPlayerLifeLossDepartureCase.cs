using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c and 603.10a: the permanent's own death fires once for the whole group.
internal sealed partial class DiesEachPlayerLifeLossDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, each player loses [1-9][0-9]* life\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
