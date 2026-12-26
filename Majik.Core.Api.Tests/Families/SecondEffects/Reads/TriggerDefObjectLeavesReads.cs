using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TriggerDefObjectLeavesReads : SecondEffectRead<TriggerDef.ObjectLeaves>
{
    internal override ReadFlow Read(TriggerDef.ObjectLeaves node, ref ReadContext read)
    {
        read.Role = node.OneOrMore ? "subject/batch" : "subject/per object";
        read.Time = ReadTime.LookBack;
        read.Add(read.Role, "simultaneous departure", read.Time);
        if (node.Whose != TriggerPlayer.APlayer) read.Add(read.Role, "Controller", read.Time);
        return ReadFlow.Children;
    }
}
