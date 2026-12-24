using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The one reader of "tap ..." and "untap ..." on chosen targets (CR 115.1, 701.26). The object is a target phrase of a
/// closed list that the games play. Any other object ("it", a group, the source) is not read, and neither is what follows
/// the targets ("it doesn't untap ...").
/// </summary>
internal static partial class TapWords
{
    [GeneratedRegex(@"^(?:another |two |two other |up to one |up to one other |up to two |up to three )?target "
        + @"(?:creatures?|lands?|artifacts?|permanents?|nonland permanents?|artifact or creature|artifact, creature, or land|creature or land)"
        + @"(?: you control| an opponent controls| you don't control| without flying)?$")]
    private static partial Regex Objects();

    /// <summary>Whether these are targets the words may name.</summary>
    internal static bool Proved(TargetSpec spec) =>
        // A writer is asked about any ability, so a target with no words here is no error.
        spec is { Max: <= 3, Filter: ZoneSelector { Zone: ZoneType.Battlefield },
            Rules: { DistinctFromRequest: null, ControlledByRequest: null } }
        && Objects().IsMatch(TargetPhraseFamily.Print(spec));

    internal static Affected.Target? Read(Phrase phrase, string verb, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(verb, StringComparison.Ordinal) || !Objects().IsMatch(text[verb.Length..])) return null;
        return RemovalPhrase.Read(phrase, text[verb.Length..], grammar);
    }

    internal static string Write(Affected who, string verb, IRenderer renderer) => verb + RemovalPhrase.Write(who, renderer).Text;
}
