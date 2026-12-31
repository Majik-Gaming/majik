using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 700.4, 701.34. Each death fires one ability, even if it proliferates more than once.
internal sealed partial class DiesProliferateDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) dies, proliferate(?: twice|, then proliferate again)?\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal)
        && Line().Match(LineText.Bare(line)) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
