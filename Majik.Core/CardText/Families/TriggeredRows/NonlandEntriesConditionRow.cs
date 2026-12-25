using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"N or more nonland permanents entered the battlefield under your control this turn" (CR 400.7).</summary>
internal sealed class NonlandEntriesConditionRow : TriggerConditionRow
{
    internal override string Id => "nonland-entries";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.NonlandPermanentsEnteredUnderYourControl;
}
