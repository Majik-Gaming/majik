using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TriggerDefEntersSelfReads : SecondEffectRead<TriggerDef.EntersSelf>
{
    internal override ReadFlow Read(TriggerDef.EntersSelf node, ref ReadContext read)
    {
        read.Add("source/entry", "Abilities", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
