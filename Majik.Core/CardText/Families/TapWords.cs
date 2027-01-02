using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The one reader of "tap ..." and "untap ..." on chosen targets (CR 115.1, 701.26). The object is a target phrase of a
/// closed list that the games play. The source may also be named by its printed name or kind (CR 201.5).
/// </summary>
internal static partial class TapWords
{
    // The noun of a chosen target: a card type, "permanent", or two of them with "or"; several targets take the plural and
    // "and/or" (TargetPhraseFamily).
    private const string Noun = @"(?:creatures?|lands?|artifacts?|enchantments?|permanents?|nonland permanents?|noncreature artifacts?"
        + @"|artifact or creature|artifact or enchantment|artifacts and/or enchantments|artifacts and/or creatures"
        + @"|artifact, creature, or land|creature or land|creatures and/or lands)";

    [GeneratedRegex(@"^(?:another |one or two |two |two other |up to one |up to one other |up to two |up to two other "
        + @"|up to three |up to four |up to five |up to six |up to seven |X |up to X )?target " + Noun
        + @"(?: you control| an opponent controls| your opponents control| you don't control| without flying)?$")]
    private static partial Regex Objects();

    /// <summary>Whether these are targets the words may name.</summary>
    internal static bool Proved(TargetSpec spec) =>
        // A writer is asked about any ability, so a target with no words here is no error.
        (spec.Max <= 7 || spec.CountIsX || spec.MaximumQuantity == QuantityDef.AnnouncedX)
        && spec is { Filter: ZoneSelector { Zone: ZoneType.Battlefield },
            Rules: { DistinctFromRequest: null, ControlledByRequest: null } }
        && Objects().IsMatch(TargetPhraseFamily.Print(spec))
        || spec == TargetSpec.CreatureDefendingPlayerControls
        || spec == TargetSpec.LandThatPlayerControls;

    internal static Affected.Target? Read(Phrase phrase, string verb, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(verb, StringComparison.Ordinal)) return null;
        if (verb == "tap " && text.AsSpan(verb.Length).SequenceEqual(TargetSpec.CreatureDefendingPlayerControls.Description))
            return new Affected.Target(grammar.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls));
        if (verb == "tap " && phrase.HasNamedPlayer
            && text.AsSpan(verb.Length).SequenceEqual(TargetSpec.LandThatPlayerControls.Description))
            return new Affected.Target(grammar.DeclareTarget(TargetSpec.LandThatPlayerControls));
        if (!Objects().IsMatch(text[verb.Length..])) return null;
        return RemovalPhrase.Read(phrase, text[verb.Length..], grammar, exactX: true);
    }

    internal static Affected.ThisObject? ReadSource(Phrase phrase, string verb, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(verb, StringComparison.OrdinalIgnoreCase)) return null;

        var subject = phrase.Text[verb.Length..];
        // Only the pronoun needs the general filter reader. A failed source read must leave targets for the next reader.
        return subject == "it"
            ? EffectPhrases.Subject(grammar, phrase, subject) as Affected.ThisObject
            : grammar.Read<Affected.ThisObject>(NodeKind.Filter, phrase with { Text = subject });
    }

    internal static string Write(Affected who, string verb, IRenderer renderer) => verb + RemovalPhrase.Write(who, renderer).Text;
}
