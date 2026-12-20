using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.12. Death creates one firing; the paid choice can create a second firing only during resolution.
internal sealed partial class DiesOptionalManaReflexiveDamageDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+) dies, you may pay any amount of \{[WUBRG]\}\. When you do, it deals that much damage to any target\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal) && Line().Match(line) is { Success: true } match
            && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
}
