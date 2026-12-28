using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ReturnCostCardReads : SecondEffectRead<EffectDef.ReturnCostCard>
{
    internal override ReadFlow Read(EffectDef.ReturnCostCard node, ref ReadContext read)
    {
        read.Add("operand/committed sacrifice", "zone identity", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
