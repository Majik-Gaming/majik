using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"return a creature you control to its owner's hand", "return another permanent you control to its owner's hand",
/// "return two lands you control to their owner's hand" (CR 608.2d): the noun is a target phrase's, with no "target".</summary>
internal static partial class ReturnYouControlWords
{
    private const string Verb = "return ";
    private const string One = " to its owner's hand";
    private const string Many = " to their owner's hand";
    private const string Control = " you control";

    [GeneratedRegex(@"^(?<upto>up to )?(?<count>a|an|another|two|three) (?<noun>.+ you control)$")]
    private static partial Regex Chosen();

    [GeneratedRegex(@"\b(creature|permanent|land|artifact|enchantment)s(?= you control$)")]
    private static partial Regex Plural();

    [GeneratedRegex(@"\b(creature|permanent|land|artifact|enchantment)(?= you control$)")]
    private static partial Regex Singular();

    internal static EffectDef.ReturnChosenToOwnersHand? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var several = text.EndsWith(Many, StringComparison.Ordinal);
        var suffix = several ? Many : One;
        if (!text.EndsWith(suffix, StringComparison.Ordinal) || text.Length <= Verb.Length + suffix.Length
            || Chosen().Match(text[Verb.Length..^suffix.Length]) is not { Success: true } match) return null;
        var word = match.Groups["count"].Value;
        var count = word is "a" or "an" or "another" ? 1 : LineText.NumberOf(word);
        var upTo = match.Groups["upto"].Success;
        if (count > 1 != several || upTo && count == 1) return null;
        var noun = match.Groups["noun"].Value;
        if (several)
        {
            if (!Plural().IsMatch(noun)) return null;
            noun = Plural().Replace(noun, "$1");
        }

        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = "target " + noun }) is not
            { Min: 1, Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } }) return null;
        if (word == "another") filter &= ObjectFilter.Other;
        var effect = new EffectDef.ReturnChosenToOwnersHand(new Affected.Each(Selector.Permanents(filter)), count, upTo);
        return Write(effect) == text ? effect : null;
    }

    /// <summary>The words of the effect, or null when it has none.</summary>
    internal static string? Write(EffectDef.ReturnChosenToOwnersHand effect)
    {
        if (effect.From is not { Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } }) return null;
        var other = false;
        if (filter is ObjectFilter.And(var rest, var last) && last == ObjectFilter.Other) (filter, other) = (rest, true);
        var printed = TargetPhraseFamily.Print(new TargetSpec(Selector.Permanents(filter), 1, 1, new TargetRules(false)));
        var noun = printed["target ".Length..];
        if (!noun.EndsWith(Control, StringComparison.Ordinal)) return null;
        if (effect.Count == 1)
        {
            if (effect.UpTo) return null;
            var article = other ? "another" : "aeiou".Contains(noun[0], StringComparison.Ordinal) ? "an" : "a";
            return $"{Verb}{article} {noun}{One}";
        }

        if (other || !Singular().IsMatch(noun) || LineText.NumberWord(effect.Count) is not { } number) return null;
        return $"{Verb}{(effect.UpTo ? "up to " : "")}{number} {Singular().Replace(noun, "$1s")}{Many}";
    }
}
