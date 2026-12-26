using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostDefSacrificeReads : SecondEffectRead<CostDef.Sacrifice>
{
    internal override ReadFlow Read(CostDef.Sacrifice node, ref ReadContext read)
    {
        read.EnterCost();
        read.Add(read.Role, "Controller", read.Time);
        return ReadFlow.Children;
    }
}
