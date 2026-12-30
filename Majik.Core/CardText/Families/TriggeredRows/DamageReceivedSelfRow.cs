using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One positive batch of damage to the bearer (CR 120.4, 120.8, 603.2c).
/// It supplies no one dealer or player. Damage to the bearer can leave only its last known information
/// for a later instruction (CR 113.7a, 400.7, 608.2h).</summary>
internal sealed class DamageReceivedSelfRow : TriggerEventRow
{
    internal override string Id => "self-damage-received";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.DamageReceivedSelf;
    internal override bool RoutesThroughWatchedProduct => true;
    internal override bool AcceptsCondition(ConditionDef? condition) => condition is null;

    // A mandatory repeat remains refused (CR 104.4b). "Any target" can always name a live player, so a
    // chosen target of the counted damage can end the loop (CR 733.3).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect.DealsDamageTo(recipient =>
            recipient is Affected.Each each && !ExcludesSource(each.Filter)
            || recipient is Affected.Target { Slot: var slot } && slot >= 0 && slot < targets.Count
                && !(targets[slot] == TargetSpec.AnyTarget() && effect is EffectDef.DealDamage
                    { Amount: QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.DamageReceived } })
                && !targets[slot].Rules.NotItsSource && !ExcludesSource(targets[slot]));

    private static bool ExcludesSource(TargetSpec target) =>
        target == TargetSpec.Player() || target == TargetSpec.Opponent()
        || target == TargetSpec.PlayerOrPlaneswalker() || target == TargetSpec.OpponentOrPlaneswalker()
        || target == TargetSpec.CreatureAnOpponentControls() || target == TargetSpec.CreatureYouDontControl()
        || ExcludesSource(target.Filter);

    private static bool ExcludesSource(Selector selector) =>
        selector is ZoneSelector { Zone: not ZoneType.Battlefield }
        || selector is ZoneSelector { Filter: var filter } && ExcludesSource(filter);

    private static bool ExcludesSource(ObjectFilter filter) => filter switch
    {
        ObjectFilter.NotTheSource or ObjectFilter.ControlledByAnOpponent or ObjectFilter.HigherPowerThanSource => true,
        ObjectFilter.And both => ExcludesSource(both.A) || ExcludesSource(both.B),
        ObjectFilter.Or either => ExcludesSource(either.A) && ExcludesSource(either.B),
        _ => false,
    };

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.NewToken | TriggerOffer.Once
        | (trigger is TriggerDef.DamageReceivedSelf { CombatOnly: true }
            ? TriggerOffer.CombatDamageReceivedAmount : TriggerOffer.DamageReceivedAmount);
}
