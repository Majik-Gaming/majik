using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The attached creature's combat hit to a player, proved with damage-counted token creation (CR 510.2, 603.2).</summary>
internal sealed class AttachedCombatDamageRow : TriggerEventRow
{
    internal override string Id => "attached-combat-damage";
    internal override bool ReservesRecords => true;

    internal override TriggerOffer RequiredInstructionOffers => TriggerOffer.CombatDamageAmount | TriggerOffer.NewToken;

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Player | RequiredInstructionOffers;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttachedCreatureHitsAPlayer;
}
