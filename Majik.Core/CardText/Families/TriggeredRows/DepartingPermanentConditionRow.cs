using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.4, 603.10a. "It" is the individual permanent that left, even in an "or another" event.</summary>
internal sealed class DepartingPermanentConditionRow : TriggerConditionRow
{
    internal override string Id => "departing-permanent";
    internal override bool LooksBack => true;
    internal override bool Matches(ConditionDef condition) => NamesDepartingObject(condition);

    internal static bool NamesDepartingObject(ConditionDef condition) =>
        condition is ConditionDef.DepartingPermanent or ConditionDef.DamageToDepartingPermanent or ConditionDef.DepartedWithout;
    internal override bool AcceptsEvent(TriggerDef trigger) =>
        trigger is TriggerDef.DiesSelf or TriggerDef.LeavesSelf
            or TriggerDef.ObjectLeaves { OneOrMore: false };

    internal override TriggerOffer Needs(TriggerDef trigger, ConditionDef condition) =>
        (trigger is TriggerDef.ObjectLeaves ? TriggerOffer.Object : TriggerOffer.Source)
        | (condition is ConditionDef.DamageToDepartingPermanent { Dealer: not null } ? TriggerOffer.Source : TriggerOffer.None);
}
