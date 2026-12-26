using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostDefTapTotalPowerReads : SecondEffectRead<CostDef.TapTotalPower>
{
    internal override ReadFlow Read(CostDef.TapTotalPower node, ref ReadContext read)
    {
        read.EnterCost();
        read.Add(read.Role, "Controller", read.Time);
        read.Uncovered(read.Role + "/filter");
        return ReadFlow.Children;
    }
}
