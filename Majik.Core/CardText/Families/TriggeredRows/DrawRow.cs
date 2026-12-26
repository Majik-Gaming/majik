using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Draw one to three cards or a card for each damage dealt by the triggering hit (CR 120.4b, 121.2).
/// "You may" is one choice for one card or for the full event amount (CR 603.5).</summary>
internal sealed class DrawRow : TriggerInstructionRow
{
    private const string EventWords = "draw that many cards";

    internal override string Id => "draw";
    internal override bool Records(EffectDef effect) => effect is EffectDef.Draw;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 or 3 } or QuantityDef.TriggeringCombatDamage };

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } or QuantityDef.TriggeringCombatDamage };

    internal override bool Joins(EffectDef effect) => base.Joins(effect) || ReadsCombatDamage(effect);

    internal override TriggerOffer Needs(EffectDef effect) =>
        ReadsCombatDamage(effect) ? TriggerOffer.CombatDamageAmount : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase is { EventAmount: TriggerAmountKind.CombatDamage, Text: EventWords }
            ? new EffectDef.Draw(new QuantityDef.TriggeringCombatDamage()) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => ReadsCombatDamage(effect) ? EventWords : null;

    private static bool ReadsCombatDamage(EffectDef effect) => effect is EffectDef.Draw { Count: QuantityDef.TriggeringCombatDamage };
}
