using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ReanimateAndAttachReads : SecondEffectRead<EffectDef.ReanimateAndAttach>
{
    internal override ReadFlow Read(EffectDef.ReanimateAndAttach node, ref ReadContext read)
    {
        read.Add("operand/returned creature", "object incarnation", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
