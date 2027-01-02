using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.6c, 603.10a. The trigger looks back at the object that left.</summary>
internal sealed class SelfLeavesRow : WatchedTriggerEventRow<TriggerDef.LeavesSelf>
{
    internal override string Id => "self-leaves";
    internal override bool LooksBack => true;
    internal override bool ReservesRecords => true;
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.Once;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.LeavesSelf("this creature")];
    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.LeavesSelf)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.LeavesSelf.PrintedReference);

    protected override string SourceIn(TriggerDef.LeavesSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.LeavesSelf({writer.Self(trigger.PrintedReference)})";
}

public sealed class LeavesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.LeavesSelf>(
    "trigger.leaves-self", "When ", "leaves the battlefield", self => new(self), trigger => trigger.PrintedReference,
    "CR 603.6c", "CR 603.10a");
