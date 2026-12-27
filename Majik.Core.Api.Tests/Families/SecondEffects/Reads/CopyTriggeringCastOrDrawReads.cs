using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CopyTriggeringCastOrDrawReads : SecondEffectRead<EffectDef.CopyTriggeringCastOrDraw>
{
    internal override ReadFlow Read(EffectDef.CopyTriggeringCastOrDraw node, ref ReadContext read)
    {
        read.Add("operand/triggering cast", "retargeting", ReadTime.Resolve);
        read.Add("operand/triggering cast", "copy prohibition", ReadTime.Resolve);
        read.Add("operand/triggering cast", "last known information", ReadTime.Resolve);
        read.Add("operand/triggering cast", "chosen mode", ReadTime.Resolve);
        read.Add("operand/triggering cast", "additional firings", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
