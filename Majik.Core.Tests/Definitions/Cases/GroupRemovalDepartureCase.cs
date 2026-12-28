using System.Text.RegularExpressions;
using Majik.Core.CardText.Families;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4: a sweep on its source's death sees the old permanent, including a token copy.
internal sealed partial class GroupRemovalDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) (?:dies|is put into a graveyard from the battlefield), (?<effect>(?:destroy|exile) .+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups["self"].Value)
        && GroupRemovalFamily.ReadRemoval(SliceInfo.Sentence(match.Groups["effect"].Value)) is not null
            ? DepartureFirings.Dies : null;
}
