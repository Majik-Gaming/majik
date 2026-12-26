using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TriggerDefObjectEntersReads : SecondEffectRead<TriggerDef.ObjectEnters>
{
    internal override ReadFlow Read(TriggerDef.ObjectEnters node, ref ReadContext read)
    {
        read.Role = node.OneOrMore ? "subject/batch" : "subject/per object";
        read.Time = ReadTime.Event;
        if (node.OneOrMore) read.Add(read.Role, "simultaneous entry", read.Time);
        if (node.Whose != TriggerPlayer.APlayer) read.Add(read.Role, "Controller", read.Time);
        return ReadFlow.Children;
    }
}
