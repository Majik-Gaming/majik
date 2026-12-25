using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Creatures you control have total power N or greater" (CR 109.5, 613.4).</summary>
internal sealed class TotalPowerConditionRow : TriggerConditionRow
{
    internal override string Id => "total-power";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.CreaturesYouControlTotalPower;
}
