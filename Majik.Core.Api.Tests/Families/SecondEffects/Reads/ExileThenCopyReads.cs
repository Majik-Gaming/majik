using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileThenCopyReads : SecondEffectRead<EffectDef.ExileThenCopy>
{
    internal override ReadFlow Read(EffectDef.ExileThenCopy node, ref ReadContext read)
    {
        read.Add("operand/copied permanent", "last controller", ReadTime.Resolve);
        read.Add("operand/copied permanent", "zone replacement", ReadTime.Resolve);
        read.Add("operand/copied permanent", "spell copy", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
