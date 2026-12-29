using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4. The copied source's own death watches the move into the graveyard.
internal sealed partial class MillCohortDepartureCases : DepartureCase.LineRule
{
    [GeneratedRegex(@"^(?:[^,]+ — )?(?:When|Whenever) (?<self>.+?)(?: or another creature| enters or)? dies, (?:(?:(?:target|each) (?:player|opponent) )?mills? (?:a card|[a-z]+ cards)|target creature you don't control gets -[0-9]+/-[0-9]+ until end of turn|return target land card from your graveyard to your hand)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Death();

    internal override DepartureFirings? Match(string face, string line) =>
        Death().Match(LineText.Bare(line)) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
