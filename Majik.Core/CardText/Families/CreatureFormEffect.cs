using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families;

/// <summary>A creature type replaces the source's creature types until end of turn (CR 205.1a, 611.2a).</summary>
internal static partial class CreatureFormEffect
{
    [GeneratedRegex(@"\Auntil end of turn, (?<self>.+) becomes an? (?<subtype>[A-Z][A-Za-z ]+) with base power and toughness (?<p>-?[0-9]+)/(?<t>-?[0-9]+) and gains (?<keyword>[a-z]+)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    internal static EffectDef.BecomeCreatureForm? Read(Phrase phrase)
    {
        const string prefix = "until end of turn, ";
        if (!phrase.Text.StartsWith(prefix, StringComparison.Ordinal)
            || Printed().Match(phrase.Text) is not { Success: true } words
            || CreatureTypes.ToSubtype(words.Groups["subtype"].Value) is not { } subtype
            || !CreatureTypes.IsCreatureType(subtype)
            || !int.TryParse(words.Groups["p"].ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(words.Groups["t"].ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var toughness))
            return null;
        var self = words.Groups["self"].Value;
        var keyword = words.Groups["keyword"].Value;
        if (!SelfReference.IsWholeReference(self, phrase.Card) || !GrantedKeywordFamily.IsPlain(keyword)) return null;

        var form = new EffectDef.BecomeCreatureForm(self, subtype, power, toughness, SliceInfo.Sentence(keyword));
        return Render(form) == phrase.Text ? form : null;
    }

    internal static string Render(EffectDef.BecomeCreatureForm form)
    {
        var subtype = form.Subtype == CardSubtype.TimeLord ? "Time Lord" : form.Subtype.ToString();
        return $"until end of turn, {form.PrintedReference} becomes {SliceInfo.Article(subtype)} {subtype} "
            + $"with base power and toughness {DefinitionLiterals.Number(form.Power)}/{DefinitionLiterals.Number(form.Toughness)} "
            + $"and gains {SliceInfo.Lower(form.Keyword)}";
    }
}
