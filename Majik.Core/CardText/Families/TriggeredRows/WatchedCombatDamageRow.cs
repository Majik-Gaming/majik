using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One firing per combat hit (CR 510.2, 603.2c). "A player" and "an opponent" introduce a player for the
/// instruction to reference. "You" already denotes the controller (CR 109.5). Every one of these hits names its dealer.</summary>
internal sealed class WatchedCombatDamageRow : TriggerEventRow
{
    internal override string Id => "watched-combat-damage";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | (trigger is TriggerDef.ObjectHitsAPlayer { To: TriggerPlayer.You } ? TriggerOffer.CombatDealer
            : trigger is TriggerDef.ObjectHitsAPlayer { Recipient: CombatHitRecipient.PlayerOrBattle } ? TriggerOffer.None
            : TriggerOffer.Player)
        | TriggerOffer.BattlefieldCreature | TriggerOffer.Object | TriggerOffer.WatchedEntryOrAttack
        | (trigger is TriggerDef.ObjectHitsAPlayer { What: ObjectFilter.HasCardType { Type: CardType.Creature }
                or ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature } } }
            or TriggerDef.YourCreatureSubtypeHitsAPlayer
            ? TriggerOffer.CombatDamageAmount : TriggerOffer.None);

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;
}
