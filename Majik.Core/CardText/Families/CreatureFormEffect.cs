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

    internal static EffectDef.BecomeForm? Read(Phrase phrase)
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

        var form = new EffectDef.BecomeForm(self)
        {
            Subtypes = Seq.Of(subtype),
            Power = new QuantityDef.Fixed(power),
            Toughness = new QuantityDef.Fixed(toughness),
            Keywords = Seq.Of(SliceInfo.Sentence(keyword)),
            UntilEndOfTurn = true,
        };
        return Render(form) == phrase.Text ? form : null;
    }

    /// <summary>The words of the form that ends with the turn; null for any other shape.</summary>
    internal static string? Render(EffectDef.BecomeForm form)
    {
        if (form is not
            {
                UntilEndOfTurn: true, Type: null, Subtypes: [var only], Keywords: [var keyword],
                Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness,
                Protection: null, ProtectionFromThatSpell: false, Quoted: null,
            }) return null;
        var subtype = only == CardSubtype.TimeLord ? "Time Lord" : only.ToString();
        return $"until end of turn, {form.PrintedReference} becomes {SliceInfo.Article(subtype)} {subtype} "
            + $"with base power and toughness {DefinitionLiterals.Number(power.Value)}/{DefinitionLiterals.Number(toughness.Value)} "
            + $"and gains {SliceInfo.Lower(keyword)}";
    }
}
