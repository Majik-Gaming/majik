using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class SacrificesReads : SecondEffectRead<TriggerDef.Sacrifices>
{
    internal const string Subject = "subject/sacrifice";

    internal override ReadFlow Read(TriggerDef.Sacrifices node, ref ReadContext read)
    {
        read.Role = Subject;
        read.Time = ReadTime.LookBack;
        read.Add(Subject, "Controller", ReadTime.LookBack);
        if (node.OneOrMore) read.Add(Subject, "simultaneous sacrifice", ReadTime.LookBack);
        return ReadFlow.Children;
    }
}
