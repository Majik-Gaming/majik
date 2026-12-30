using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4. A printed death trigger looks back after a graveyard move,
// including a sacrifice. The number, recipient and method of discard cannot change that timing.
internal sealed partial class DiscardOnDeathDepartureCases : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, (?:(?:(?:target (?:player|opponent)|each (?:player|opponent)) discards |discard )[^.]+|you may draw a card\. If you do, discard a card)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
