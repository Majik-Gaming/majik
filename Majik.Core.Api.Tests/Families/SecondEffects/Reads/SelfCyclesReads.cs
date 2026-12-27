using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class SelfCyclesReads : SecondEffectRead<TriggerDef.SelfCycles>
{
    internal override ReadFlow Read(TriggerDef.SelfCycles node, ref ReadContext read)
    {
        read.Add("source/cycle", "zone identity", ReadTime.Event);
        read.Add("source/cycle", "Controller", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
