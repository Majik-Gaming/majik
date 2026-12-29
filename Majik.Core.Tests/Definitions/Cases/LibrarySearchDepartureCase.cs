using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4: the graveyard half of either event sees its source as it last was on the battlefield.
internal sealed partial class LibrarySearchDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) (?:dies|enters or is put into a graveyard from the battlefield), you may search your library for .+, then shuffle\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
