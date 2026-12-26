using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Only the source's own entry offers the result of paying its linked printed kicker (CR 400.7d, 702.33e).</summary>
internal sealed class KickedConditionRow : TriggerConditionRow
{
    internal override string Id => "kicked";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceWasKicked;

    // A token made by the instruction is not a spell copy and cannot satisfy the condition (CR 707.2, 707.10).
    internal override TriggerOffer Offers => TriggerOffer.Once;

    internal override bool AcceptsEvent(TriggerDef trigger) => trigger is TriggerDef.EntersSelf;
}
