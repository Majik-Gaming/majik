using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The attached creature's combat damage to a player (CR 301.5f, 510.2, 603.2).</summary>
internal sealed class AttachedCombatDamageRow : TriggerEventRow
{
    internal override string Id => "attached-combat-damage";
    internal override bool ReservesRecords => true;

    // The graveyard target filter keeps the attachment as its source even after it leaves (CR 113.7a, 608.2b).
    internal static TriggerOffer AttachedOffers =>
        TriggerOffer.Source | TriggerOffer.Player | TriggerOffer.CombatDamageAmount | TriggerOffer.NewToken | TriggerOffer.DamageDealer;

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        trigger is TriggerDef.AttachedCreatureHitsAPlayer { Recipient: CombatHitRecipient.PlayerOrBattle }
            ? AttachedOffers & ~TriggerOffer.Player
            : AttachedOffers;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttachedCreatureHitsAPlayer
        { Damage: DealtDamage.Combat, Damaged: TriggerPlayer.APlayer };
}

/// <summary>The attached creature's damage in the other shapes: any damage, and damage to an opponent (CR 102.3,
/// 120.3).</summary>
internal sealed class AttachedDamageRow : TriggerEventRow
{
    internal override string Id => "attached-damage";
    internal override bool ReservesRecords => true;

    internal override TriggerOffer Offers(TriggerDef trigger) => AttachedCombatDamageRow.AttachedOffers;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttachedCreatureHitsAPlayer hit
        && (hit.Damage != DealtDamage.Combat || hit.Damaged != TriggerPlayer.APlayer);
}
