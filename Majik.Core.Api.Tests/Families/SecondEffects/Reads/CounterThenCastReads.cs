using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CounterThenCastReads : SecondEffectRead<EffectDef.CounterThenCast>
{
    internal override ReadFlow Read(EffectDef.CounterThenCast node, ref ReadContext read)
    {
        read.Add("counter and resolving cast", "committed exile object", ReadTime.Resolve);
        read.Add("counter and resolving cast", "additional price", ReadTime.Pay);
        return ReadFlow.Stop;
    }
}
