using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.3a, 603.2. The controller's attackers are watched individually.</summary>
internal sealed class ControlledSubtypeAttackRow : TriggerEventRow
{
    internal override string Id => "controlled-subtype-attack";
    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectAttacks { Whose: TriggerPlayer.You, Goaded: false, Host: null } attack
        && ObjectAttacksTriggerFamily.IsCreatureSubtype(attack.What);
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent;
    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        effect is EffectDef.KeywordAction { Action: KeywordActionKind.Bolster };
}
