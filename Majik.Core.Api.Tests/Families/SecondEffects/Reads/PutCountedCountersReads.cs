using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PutCountedCountersReads : SecondEffectRead<EffectDef.PutCountedCounters>
{
    internal override ReadFlow Read(EffectDef.PutCountedCounters node, ref ReadContext read)
    {
        if (node is { Who: Affected.ThisObject, Count: QuantityDef.RevealedTopCount })
        {
            read.Add("source/reveal counter placement", "counter replacement", ReadTime.Resolve);
            read.Add("source/reveal counter placement", "zone identity", ReadTime.Resolve);
        }
        else if (node is { Who: Affected.ThisObject, Count: QuantityDef.ControlledByNamedPlayer })
            read.Add("source/named player counter placement", "counter replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
