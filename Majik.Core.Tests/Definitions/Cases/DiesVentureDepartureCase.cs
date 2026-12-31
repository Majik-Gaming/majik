using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>CR 603.6c, 603.10a, 701.49. The controller's venture is triggered by the source dying.</summary>
internal sealed partial class DiesVentureDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) dies, venture into the dungeon\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal)
        && Line().Match(LineText.Bare(line)) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
