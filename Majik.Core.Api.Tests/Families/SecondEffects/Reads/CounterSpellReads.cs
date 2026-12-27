using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CounterSpellReads : SecondEffectRead<EffectDef.CounterSpell>
{
    internal override ReadFlow Read(EffectDef.CounterSpell node, ref ReadContext read)
    {
        if (node.Destination == ZoneType.Exile)
            read.Add("counter destination", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
