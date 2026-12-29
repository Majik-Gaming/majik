using System.Text.RegularExpressions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families.SpellInstructionRows;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 700.4. Milling and drawing are two instructions of one self-death trigger.
internal sealed partial class DiesMillThenDrawDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) dies, mill (?<mill>[^,.]+), then draw (?<draw>[^,.]+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal)
        && Line().Match(LineText.Bare(line)) is { Success: true } match
        && CardCount.Read(match.Groups["mill"].ValueSpan, extended: true) is not null
        && CardCount.Read(match.Groups["draw"].ValueSpan, extended: true) is not null
        && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
