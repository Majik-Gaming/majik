using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You have max speed" (CR 702.179e).</summary>
internal sealed class MaxSpeedConditionRow : TriggerConditionRow
{
    internal override string Id => "max-speed";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.MaxSpeed;
}
