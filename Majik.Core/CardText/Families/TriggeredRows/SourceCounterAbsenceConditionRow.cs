using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 122.1, 603.4. The original source has no counters of the named kind at firing and resolution.</summary>
internal sealed class SourceCounterAbsenceConditionRow : TriggerConditionRow
{
    internal override string Id => "source-counter-absence";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SelfHasFewerCounters
        { Below: 1, PrintedReference: not "it" };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourcePermanent;
}
