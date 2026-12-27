using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The attached creature's combat hit to a player (CR 301.5f, 510.2, 603.2).</summary>
internal sealed class AttachedCombatDamageRow : TriggerEventRow
{
    internal override string Id => "attached-combat-damage";
    internal override bool ReservesRecords => true;

    private const TriggerOffer TokenOffers = TriggerOffer.CombatDamageAmount | TriggerOffer.NewToken;

    internal override TriggerOffer RequiredInstructionOffers(EffectDef effect) =>
        JoinedRow.IsLifeThenOptionalReturn(effect) ? TriggerOffer.None : TokenOffers;

    // The graveyard target filter keeps the attachment as its source even after it leaves (CR 113.7a, 608.2b).
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.Player | TokenOffers;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttachedCreatureHitsAPlayer;
}
