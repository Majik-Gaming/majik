using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Counter the exact spell that triggered this ability (CR 608.2h, 701.6a).</summary>
internal sealed class CounterCastRow : TriggerInstructionRow
{
    internal const string Words = "counter that spell";
    internal const string UnlessDiscard = Words + " unless its controller discards a card";

    internal static string WordsOf(EffectDef.CounterTriggeringCast counter) =>
        counter.UnlessControllerDiscards ? UnlessDiscard : Words;

    internal override string Id => "counter-cast";
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.CounterTriggeringCast { TargetingSpell: true } ? TriggerOffer.TargetingSpell : TriggerOffer.ExactCast;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) => effect is EffectDef.CounterTriggeringCast;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase switch
        {
            { Text: Words, HasExactCast: true, AsStep: false } => new EffectDef.CounterTriggeringCast(),
            { Text: UnlessDiscard, HasTargetingSpell: true, AsStep: false } =>
                new EffectDef.CounterTriggeringCast(TargetingSpell: true, UnlessControllerDiscards: true),
            _ => null,
        };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CounterTriggeringCast counter ? WordsOf(counter) : null;
}
