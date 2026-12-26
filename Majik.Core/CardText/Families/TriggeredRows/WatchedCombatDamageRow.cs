using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A creature you control deals combat damage to a player, one by one (CR 510.2, 603.2c). The damaged player is
/// "that player". The record stamps the creature and the amount, but no game reads "that creature" or "that much" after
/// a hit yet, so neither is offered.</summary>
internal sealed class WatchedCombatDamageRow : TriggerEventRow
{
    internal override string Id => "watched-combat-damage";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Player | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;
}
