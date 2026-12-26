using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class QuantityDefTriggeringCastTargetCountReads : SecondEffectRead<QuantityDef.TriggeringCastTargetCount>
{
    internal override ReadFlow Read(QuantityDef.TriggeringCastTargetCount node, ref ReadContext read)
    {
        read.Add("operand/cast target count", "target choices", ReadTime.Event);
        read.Add("operand/cast target count", "retargeting", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
