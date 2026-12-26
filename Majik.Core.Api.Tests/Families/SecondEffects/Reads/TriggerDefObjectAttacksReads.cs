using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TriggerDefObjectAttacksReads : SecondEffectRead<TriggerDef.ObjectAttacks>
{
    internal override ReadFlow Read(TriggerDef.ObjectAttacks node, ref ReadContext read)
    {
        read.Role = "subject/per object";
        read.Time = ReadTime.Event;
        if (node.Whose != TriggerPlayer.APlayer) read.Add(read.Role, "Controller", read.Time);
        return ReadFlow.Children;
    }
}
