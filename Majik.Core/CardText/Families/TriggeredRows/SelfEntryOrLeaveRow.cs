using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class SelfEntryOrLeaveRow : WatchedTriggerEventRow<TriggerDef.EntersOrLeavesSelf>
{
    internal const string Name = "self-entry-or-leave";
    internal override string Id => Name;
    internal override bool LooksBack => true;
    internal override bool ReservesRecords => true;
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.NewToken;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.EntersOrLeavesSelf("this artifact")];
    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.EntersOrLeavesSelf)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.EntersOrLeavesSelf.PrintedReference);
    protected override string SourceIn(TriggerDef.EntersOrLeavesSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.EntersOrLeavesSelf({writer.Self(trigger.PrintedReference)})";
}

public sealed class EntersOrLeavesSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.EntersOrLeavesSelf>(
    "trigger.enters-or-leaves-self", "When ", TriggerDef.EntersOrLeavesSelf.Verb, self => new(self), trigger => trigger.PrintedReference,
    "CR 603.6a", "CR 603.6c", "CR 603.10a");
