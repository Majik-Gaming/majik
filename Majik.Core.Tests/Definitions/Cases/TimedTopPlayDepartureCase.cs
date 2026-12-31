using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: a creature that exiles its controller’s library top on death sees its own departure.
internal sealed partial class TimedTopPlayDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, exile the top card of your library\. (?:Until the end of your next turn, you may play (?:it|that card)|You may play (?:it|that card) until the end of your next turn)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
