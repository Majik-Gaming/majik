using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 701.21a: the permanent's own death fires once.
internal sealed partial class DiesEachPlayerSacrificesDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, each player sacrifices [^.]+ of their choice\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
