using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// A library placement on the source's own death fires even for a token (CR 603.6c, 700.4, 111.7).
internal sealed partial class DiesLibraryPlacementDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, (?:you may )?(?:shuffle [^.]+ into|put [^.]+ on (?:top|the bottom|your choice of the top or bottom) of) its owner's library\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        var match = Line().Match(line);
        return match.Success && !line.Contains(" from your graveyard ", StringComparison.Ordinal)
            && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
    }
}
