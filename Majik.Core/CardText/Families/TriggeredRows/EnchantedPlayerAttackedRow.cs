using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.3b. Once for the declaration that directly attacks the Aura's host.</summary>
internal sealed class EnchantedPlayerAttackedRow : TriggerEventRow
{
    internal override string Id => "enchanted-player-attacked";

    // The source is an attached Aura, which cannot be a creature (CR 303.4d).
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.Once
        | TriggerOffer.NewToken | TriggerOffer.Player | TriggerOffer.OpponentsAttackingThatPlayer;

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true, ByAnyPlayer: false, ByOpponent: false,
            With: null, AtLeast: 1, ByCreatures: false };
}
