using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature deals combat damage to a player" or "to an opponent" (CR 510.2, 603.2). No
/// instruction row reads "that player" or "that much" yet, so neither is offered.</summary>
internal sealed class SelfCombatDamageRow : TriggerEventRow
{
    internal override string Id => "self-combat-damage";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.CombatDamageSelf;
}
