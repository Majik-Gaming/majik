using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CountedManaReads : SecondEffectRead<CostDef.CountedMana>
{
    internal override ReadFlow Read(CostDef.CountedMana node, ref ReadContext read)
    {
        read.EnterCost();
        read.Time = ReadTime.Resolve;
        return ReadFlow.Children;
    }
}
