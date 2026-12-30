using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.6c, 603.10a. The trigger looks back at the object that left.</summary>
internal sealed class SelfLeavesRow : TriggerEventRow
{
    internal override string Id => "self-leaves";
    internal override bool LooksBack => true;
    internal override bool ReservesRecords => true;
    internal override bool AcceptsControllerOnlyInstructions => false;
    internal override bool AcceptsInstruction(EffectDef effect) => effect is EffectDef.PlayersDraw { Who: Drawers.Target };
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.Once;
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.LeavesSelf;
}

public sealed class LeavesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.LeavesSelf>(
    "trigger.leaves-self", "When ", "leaves the battlefield", self => new(self), trigger => trigger.PrintedReference,
    "CR 603.6c", "CR 603.10a");
