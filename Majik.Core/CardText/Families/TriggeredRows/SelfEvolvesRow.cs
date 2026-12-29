using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class SelfEvolvesRow : WatchedTriggerEventRow<TriggerDef.SelfEvolves>
{
    internal const string Name = "self-evolves";
    internal override string Id => Name;
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.SelfEvolves()];
    internal override string PrintedReference(TriggerDef trigger) => ((TriggerDef.SelfEvolves)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.SelfEvolves.PrintedReference);

    protected override string SourceIn(TriggerDef.SelfEvolves trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.SelfEvolves({writer.Self(trigger.PrintedReference)})";
}

/// <summary>The source's own evolve ability put counters on it (CR 702.100b).</summary>
public sealed class SelfEvolvesTriggerFamily() : SelfTriggerFamily<TriggerDef.SelfEvolves>(
    "trigger.self-evolves", "Whenever ", "evolves", self => new(self), node => node.PrintedReference,
    "CR 603.2", "CR 702.100b");
