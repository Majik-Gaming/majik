using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The exact declared attacker and its defending side (CR 508.3a, 508.5, 802.2a).</summary>
internal sealed class ObjectAttackRow : TriggerEventRow
{
    internal override string Id => "object-attack";

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectAttacks { Host: null, Goaded: false };

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        | AttackerOffers | (((TriggerDef.ObjectAttacks)trigger).Against == TriggerDef.AttackedSide.Opponent
            ? TriggerOffer.Player : TriggerOffer.None);

    internal const TriggerOffer AttackerOffers = TriggerOffer.Object | TriggerOffer.BattlefieldCreature | TriggerOffer.DamageDealer
        | TriggerOffer.WatchedEntryOrAttack | TriggerOffer.Attack | TriggerOffer.DefendingPlayer | TriggerOffer.ObjectController;
}
