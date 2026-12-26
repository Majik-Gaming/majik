using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// The printed trigger looks back at its source and fires for every way it leaves the battlefield (CR 603.6c, 603.10a).
internal sealed partial class LeavesReturnExiledDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) leaves the battlefield, (put the exiled card into its owner's hand|return the exiled cards? to the battlefield under (its owner's|their owners') control)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? new DepartureFirings(1, 1, 1) : null;
}
