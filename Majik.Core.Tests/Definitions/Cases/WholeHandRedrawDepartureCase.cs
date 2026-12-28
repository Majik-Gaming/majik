using System.Text.RegularExpressions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.10a, 700.4: this self-departure can fire even when the permanent is not a creature.
internal sealed partial class WholeHandRedrawDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) (?:enters or )?(?:dies|is put into a graveyard from the battlefield), (?<effect>.+)\.$")]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        if (!line.StartsWith("When ", StringComparison.Ordinal)
            || Line().Match(LineText.Bare(line)) is not { Success: true } match
            || !DepartureText.NamesSelf(face, match.Groups["self"].Value)) return null;
        var effect = match.Groups["effect"].Value;
        return WholeHandRedrawPhrase.Starts(effect)
            && WholeHandRedrawPhrase.Read(new Phrase(effect), Grammar.Engine.Start()) is not null
            ? DepartureFirings.Dies : null;
    }
}
