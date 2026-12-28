using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"One or more" creatures you control deal combat damage to a player (CR 510.2, 603.2c): once for each player
/// hit at one time, so there is no one object; the damaged player is "that player".</summary>
internal sealed class GroupCombatDamageRow : TriggerEventRow
{
    internal override string Id => "group-combat-damage";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Player | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) => IsGroupedHit(trigger);

    internal static bool IsGroupedHit(TriggerDef trigger) =>
        trigger is TriggerDef.YourCreaturesHitAPlayer or TriggerDef.YourCreatureSubtypeGroupHitsAPlayer;
}
