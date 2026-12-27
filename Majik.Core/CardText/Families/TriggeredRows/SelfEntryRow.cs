using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When this [permanent] enters" (CR 603.6a): the source's own entry. It is a permanent as it triggers; an
/// instruction that changes it asks again as it resolves (CR 400.7).</summary>
internal sealed class SelfEntryRow : TriggerEventRow
{
    internal override string Id => "self-entry";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.AnnouncedX
        | (trigger is TriggerDef.EntersSelf { PrintedReference: "this Aura" } ? TriggerOffer.Host : TriggerOffer.None)
        | (trigger is TriggerDef.EntersSelf { PrintedReference: { Length: > 0 } name }
            && (name == "this creature" || !name.StartsWith("this ", StringComparison.Ordinal))
            ? TriggerOffer.SelfCreatureEntry : TriggerOffer.None);

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.EntersSelf;
}
