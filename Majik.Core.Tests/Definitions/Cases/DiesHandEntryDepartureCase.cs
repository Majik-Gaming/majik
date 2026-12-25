using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// "When this creature dies, you may put a ... card from your hand onto the battlefield": the trigger looks back at its
// source, and fires whatever the hand holds (CR 603.6c, 603.10a, 700.4).
internal sealed partial class DiesHandEntryDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) dies, you may put an? [^.]*\bcard\b[^.]* from your hand onto the battlefield[^.]*\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        Line().Match(line) is { Success: true } match && DepartureText.NamesSelf(face, match.Groups[1].Value)
            ? DepartureFirings.Dies : null;
}
