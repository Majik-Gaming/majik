using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class DoubleCountersReads : SecondEffectRead<EffectDef.DoubleCounters>
{
    internal override ReadFlow Read(EffectDef.DoubleCounters node, ref ReadContext read)
    {
        read.Add("permanent/counter doubling", "counter replacement", ReadTime.Resolve);
        read.Add("permanent/counter doubling", "current counters", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
