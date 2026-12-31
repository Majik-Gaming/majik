using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One attack or one block declaration by the bearer (CR 508.3a, 509.3a).
/// Both branches supply the source. A block does not supply a defending player or one opponent's attacker.</summary>
internal sealed class AttacksOrBlocksSelfRow : TriggerEventRow
{
    internal override string Id => "self-attacks-or-blocks";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttacksOrBlocksSelf { SaysWhen: false }
        or TriggerDef.AttacksOrBlocksSelf { Host: not null };
    internal override bool RoutesThroughWatchedProduct => true;
    internal override bool AcceptsCondition(ConditionDef? condition) => condition is null or ConditionDef.YouControl;

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.NewToken | TriggerOffer.Once;
}
