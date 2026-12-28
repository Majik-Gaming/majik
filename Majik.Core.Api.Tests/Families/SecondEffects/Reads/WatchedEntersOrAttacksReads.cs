using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class WatchedEntersOrAttacksReads : SecondEffectRead<TriggerDef.WatchedEntersOrAttacks>
{
    internal override ReadFlow Read(TriggerDef.WatchedEntersOrAttacks node, ref ReadContext read)
    {
        read.Role = "subject/per object";
        read.Time = ReadTime.Event;
        if (node.Whose != TriggerPlayer.APlayer) read.Add(read.Role, "Controller", read.Time);
        if (node.What is ObjectFilter.IsCommander) read.Add(read.Role, "commander designation", read.Time);
        return ReadFlow.Children;
    }
}
