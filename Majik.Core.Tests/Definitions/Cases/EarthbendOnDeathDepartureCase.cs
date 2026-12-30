using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a, 700.4. Earthbend's delayed return is a separate ability from the source's death trigger.
internal sealed partial class EarthbendOnDeathDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, earthbend [1-9][0-9]*\.(?: \(.+\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
