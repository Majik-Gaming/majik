using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The source becomes a target once per announcement, regardless of repeated target slots (CR 115.7, 603.2c).</summary>
internal sealed class SelfBecomesTargetRow : TriggerEventRow
{
    internal override string Id => "self-becomes-target";
    internal override bool ReservesRecords => true;
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.BecomesTarget { PrintedReference: not null };
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        | (trigger is TriggerDef.BecomesTarget { SpellOnly: true } ? TriggerOffer.TargetingSpell : TriggerOffer.None);
}
