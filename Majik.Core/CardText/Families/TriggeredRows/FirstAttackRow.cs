using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature attacks for the first time each turn" (CR 508.3a): its own first declaration as an
/// attacker of the turn. A creature put onto the battlefield attacking was never declared (CR 508.4).</summary>
internal sealed class FirstAttackRow : WatchedTriggerEventRow<TriggerDef.FirstAttacksSelf>
{
    internal override string Id => "first-attack";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.DefendingPlayer | TriggerOffer.Attack | TriggerOffer.Once;

    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.FirstAttacksSelf("this creature")];

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.FirstAttacksSelf)trigger).PrintedReference;

    internal override string SourceReferenceParameter => nameof(TriggerDef.FirstAttacksSelf.PrintedReference);

    protected override string SourceIn(TriggerDef.FirstAttacksSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.FirstAttacksSelf({writer.Self(trigger.PrintedReference)})";
}
