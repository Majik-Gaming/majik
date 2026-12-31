using Majik.Core.Definitions;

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
        | TriggerOffer.BattlefieldCreature
        | TriggerOffer.CombatDamageAmount;

    internal static bool NeedsProduct(TriggerDef trigger) => trigger is TriggerDef.ObjectHitsAPlayer
        { Whose: not null } or TriggerDef.ObjectHitsAPlayer { Another: true }
        or TriggerDef.ObjectHitsAPlayer { Recipient: not CombatHitRecipient.Player };

    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        effect is not EffectDef.Draw || !NeedsProduct(trigger);

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;
}
