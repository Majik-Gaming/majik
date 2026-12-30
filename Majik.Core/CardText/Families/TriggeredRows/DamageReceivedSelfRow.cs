using Majik.Core.Definitions;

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

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.NewToken | TriggerOffer.Once;
}
