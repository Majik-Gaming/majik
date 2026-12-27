using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class QuantityDefSourceCountersReads : SecondEffectRead<QuantityDef.SourceCounters>
{
    internal override ReadFlow Read(QuantityDef.SourceCounters node, ref ReadContext read)
    {
        read.Add("source/counter count", "counter replacement", ReadTime.Resolve);
        read.Add("source/counter count", "last known counters", ReadTime.Resolve);
        read.Add("source/counter count", "trigger copy", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
