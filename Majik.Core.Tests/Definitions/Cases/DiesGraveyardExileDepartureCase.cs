using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: a dies trigger uses the former battlefield source.
internal sealed partial class DiesGraveyardExileDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, exile target card from an opponent's graveyard\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
