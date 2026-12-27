using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One firing per creature that deals combat damage to the named player (CR 510.2, 603.2c). The damaged player is
/// "that player". A hit on you also supplies the exact dealer for destruction.</summary>
internal sealed class WatchedCombatDamageRow : TriggerEventRow
{
    internal override string Id => "watched-combat-damage";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Player | TriggerOffer.Once
        | (trigger is TriggerDef.ObjectHitsAPlayer { To: TriggerPlayer.You } ? TriggerOffer.CombatDealer : TriggerOffer.None)
        | (trigger is TriggerDef.ObjectHitsAPlayer { What: ObjectFilter.HasCardType { Type: CardType.Creature } }
            or TriggerDef.YourCreatureSubtypeHitsAPlayer
            ? TriggerOffer.CombatDamageAmount : TriggerOffer.None);

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;
}
