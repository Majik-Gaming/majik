using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CostDefDiscardSelfReads : SecondEffectRead<CostDef.DiscardSelf>
{
    internal override ReadFlow Read(CostDef.DiscardSelf node, ref ReadContext read)
    {
        read.Add("source/discard", "zone identity", ReadTime.Pay);
        return ReadFlow.Stop;
    }
}
