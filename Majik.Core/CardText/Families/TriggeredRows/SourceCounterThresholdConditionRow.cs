using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 122.1, 603.4. Check the original source against the printed counter limit at firing and resolution.</summary>
internal sealed class SourceCounterThresholdConditionRow : TriggerConditionRow
{
    internal override string Id => "source-counter-threshold";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SelfHasFewerCounters
        { PrintedReference: not "it" };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourcePermanent;
}
