using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileThenCastCopyReads : SecondEffectRead<EffectDef.ExileThenCastCopy>
{
    internal override ReadFlow Read(EffectDef.ExileThenCastCopy node, ref ReadContext read)
    {
        read.Add("operand/copied graveyard card", "other faces", ReadTime.Resolve);
        read.Add("operand/copied graveyard card", "additional price", ReadTime.Pay);
        return ReadFlow.Stop;
    }
}
