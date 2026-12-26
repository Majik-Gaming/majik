using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TriggerDefDiesSelfReads : SecondEffectRead<TriggerDef.DiesSelf>
{
    internal override ReadFlow Read(TriggerDef.DiesSelf node, ref ReadContext read)
    {
        read.Add("source/death", "simultaneous departure", ReadTime.LookBack);
        return ReadFlow.Stop;
    }
}
