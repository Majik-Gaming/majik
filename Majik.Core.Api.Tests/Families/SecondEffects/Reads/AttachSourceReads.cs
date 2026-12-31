using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class AttachSourceReads : SecondEffectRead<EffectDef.AttachSource>
{
    internal override ReadFlow Read(EffectDef.AttachSource node, ref ReadContext read)
    {
        read.Add("operand/source attachment", "object incarnation", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
