using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class SelfBlocksCreatureRow : WatchedTriggerEventRow<TriggerDef.BlocksCreatureSelf>
{
    internal override string Id => "self-blocks-creature";

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Object | TriggerOffer.BattlefieldCreature
        | TriggerOffer.NewToken | TriggerOffer.Once;

    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.BlocksCreatureSelf()];
    internal override string PrintedReference(TriggerDef trigger) => ((TriggerDef.BlocksCreatureSelf)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.BlocksCreatureSelf.PrintedReference);

    protected override string SourceIn(TriggerDef.BlocksCreatureSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.BlocksCreatureSelf({writer.Self(trigger.PrintedReference)})";
}

internal sealed class SelfHitsCreatureRow : WatchedTriggerEventRow<TriggerDef.HitsCreatureSelf>
{
    internal override string Id => "self-hits-creature";

    // CombatDamageAmount currently means damage dealt to a player; this event supplies a permanent instead (CR 120.3).
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Object | TriggerOffer.BattlefieldCreature
        | TriggerOffer.NewToken | TriggerOffer.Once;

    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.HitsCreatureSelf(), new TriggerDef.HitsCreatureSelf("this land")];
    internal override string PrintedReference(TriggerDef trigger) => ((TriggerDef.HitsCreatureSelf)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.HitsCreatureSelf.PrintedReference);

    protected override string SourceIn(TriggerDef.HitsCreatureSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.HitsCreatureSelf({writer.Self(trigger.PrintedReference)})";
}

/// <summary>One trigger per creature the source blocks (CR 509.3b).</summary>
public sealed class SelfBlocksCreatureTriggerFamily() : SelfTriggerFamily<TriggerDef.BlocksCreatureSelf>(
    "trigger.self-blocks-creature", "Whenever ", "blocks a creature", self => new(self), node => node.PrintedReference,
    "CR 509.3b", "CR 603.2");

/// <summary>One trigger per creature that takes combat damage from the source (CR 120.8, 510.2).</summary>
public sealed class SelfHitsCreatureTriggerFamily() : SelfTriggerFamily<TriggerDef.HitsCreatureSelf>(
    "trigger.self-hits-creature", "Whenever ", "deals combat damage to a creature", self => new(self), node => node.PrintedReference,
    "CR 510.2", "CR 603.2");
