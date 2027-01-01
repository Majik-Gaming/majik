using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Counter the exact spell that triggered this ability (CR 608.2h, 701.6a), or, after "becomes the target", the
/// exact spell or ability that aimed, unless its controller pays where the words say so (CR 118.12a).</summary>
internal sealed class CounterCastRow : TriggerInstructionRow
{
    internal const string Words = "counter that spell";
    internal const string UnlessDiscard = Words + " unless its controller discards a card";
    internal const string Either = Words + " or ability";
    internal const string UnlessPays = Either + " unless its controller pays ";

    internal static string WordsOf(EffectDef.CounterTriggeringCast counter) =>
        counter.UnlessControllerDiscards ? UnlessDiscard
        : !counter.OrAbility ? Words
        : counter.UnlessControllerPays > 0 ? UnlessPays + "{" + counter.UnlessControllerPays.ToString(CultureInfo.InvariantCulture) + "}"
        : Either;

    internal override string Id => "counter-cast";
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) => effect switch
    {
        EffectDef.CounterTriggeringCast { OrAbility: true } => TriggerOffer.TargetingObject,
        EffectDef.CounterTriggeringCast { TargetingSpell: true } => TriggerOffer.TargetingSpell,
        _ => TriggerOffer.ExactCast,
    };
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) => effect is EffectDef.CounterTriggeringCast;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase switch
        {
            { Text: Words, HasExactCast: true, AsStep: false } => new EffectDef.CounterTriggeringCast(),
            { Text: UnlessDiscard, HasTargetingSpell: true, AsStep: false } =>
                new EffectDef.CounterTriggeringCast(TargetingSpell: true, UnlessControllerDiscards: true),
            { Text: Either, HasTargetingEntry: true, AsStep: false } =>
                new EffectDef.CounterTriggeringCast(TargetingSpell: true, OrAbility: true),
            { HasTargetingEntry: true, AsStep: false } when GenericPrice(phrase.Text) is { } price =>
                new EffectDef.CounterTriggeringCast(TargetingSpell: true, OrAbility: true, UnlessControllerPays: price),
            _ => null,
        };

    // "{N}" and nothing else: no card of the pool asks another price.
    private static int? GenericPrice(string words) =>
        words.StartsWith(UnlessPays + "{", StringComparison.Ordinal) && words.EndsWith('}')
        && int.TryParse(words.AsSpan(UnlessPays.Length + 1, words.Length - UnlessPays.Length - 2), NumberStyles.None,
            CultureInfo.InvariantCulture, out var price) && price > 0 ? price : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CounterTriggeringCast counter ? WordsOf(counter) : null;
}
