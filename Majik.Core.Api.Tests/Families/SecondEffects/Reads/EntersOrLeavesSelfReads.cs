using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class EntersOrLeavesSelfReads : SecondEffectRead<TriggerDef.EntersOrLeavesSelf>
{
    internal override ReadFlow Read(TriggerDef.EntersOrLeavesSelf node, ref ReadContext read)
    {
        read.Add("source/entry", "Abilities", ReadTime.Event);
        read.Add("source/departure", "simultaneous departure", ReadTime.LookBack);
        return ReadFlow.Stop;
    }
}
