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

    // The embedded pool has no supported damage-received line whose instruction can deal damage to its own source.
    // Refuse that pairing until the engine can adjudicate a mandatory loop (CR 104.4b, 733.4).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        HitsSource(effect, targets);

    private static bool HitsSource(EffectDef effect, IReadOnlyList<TargetSpec> targets) => effect switch
    {
        EffectDef.DealDamage { Recipient: Affected.Each each } => !ExcludesSource(each.Filter),
        EffectDef.DealDamage { Recipient: Affected.Target { Slot: var slot } } when slot >= 0 && slot < targets.Count =>
            !targets[slot].Rules.NotItsSource && !ExcludesSource(targets[slot]),
        EffectDef.DealDamageTogether batch => HitsSource(batch.First, targets) || HitsSource(batch.Second, targets),
        EffectDef.Sequence sequence => sequence.Steps.Any(step => HitsSource(step, targets)),
        EffectDef.WhereX counted => HitsSource(counted.Then, targets),
        EffectDef.Conditional conditional => HitsSource(conditional.Then, targets),
        _ => false,
    };

    private static bool ExcludesSource(TargetSpec target) =>
        target == TargetSpec.Player() || target == TargetSpec.Opponent()
        || target == TargetSpec.PlayerOrPlaneswalker() || target == TargetSpec.OpponentOrPlaneswalker()
        || target == TargetSpec.CreatureAnOpponentControls() || target == TargetSpec.CreatureYouDontControl()
        || ExcludesSource(target.Filter);

    private static bool ExcludesSource(Selector selector) =>
        selector is ZoneSelector zone && (zone.Zone != ZoneType.Battlefield || ExcludesSource(zone.Filter));

    private static bool ExcludesSource(ObjectFilter filter) => filter switch
    {
        ObjectFilter.NotTheSource or ObjectFilter.ControlledByAnOpponent or ObjectFilter.HigherPowerThanSource => true,
        ObjectFilter.And both => ExcludesSource(both.A) || ExcludesSource(both.B),
        ObjectFilter.Or either => ExcludesSource(either.A) && ExcludesSource(either.B),
        _ => false,
    };

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.NewToken | TriggerOffer.Once;
}
