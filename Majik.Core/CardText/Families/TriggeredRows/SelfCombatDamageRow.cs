using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature deals combat damage to a player" or "to an opponent" (CR 510.2, 603.2). "That player" is the
/// one damaged, and the event supplies the damage actually dealt.</summary>
internal sealed class SelfCombatDamageRow : TriggerEventRow
{
    internal override string Id => "self-combat-damage";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.Player | TriggerOffer.Once | TriggerOffer.CombatDamageAmount;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.CombatDamageSelf;

    internal static bool MatchesWording(TriggerDef trigger, EffectDef effect) =>
        trigger is not TriggerDef.CombatDamageSelf hit || hit switch
        {
            { SaysWhen: true, PluralSubject: false } => JoinedRow.IsCombatDamageTokenJoin(effect)
                && effect is EffectDef.Instructions { Steps: [EffectDef.SacrificeSource, _] },
            { SaysWhen: false, PluralSubject: true } => JoinedRow.IsCombatDamageTokenJoin(effect)
                && effect is EffectDef.Instructions { Steps: [_, EffectDef.PutCounters] },
            _ => !hit.SaysWhen && !hit.PluralSubject,
        };
}
