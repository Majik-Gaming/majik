using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class DestroyThenExileUntilNonlandReads : SecondEffectRead<EffectDef.DestroyThenExileUntilNonland>
{
    internal override ReadFlow Read(EffectDef.DestroyThenExileUntilNonland node, ref ReadContext read)
    {
        read.Add("operand/destruction", "committed departure", ReadTime.Resolve);
        read.Add("operand/destruction", "last controller", ReadTime.Resolve);
        read.Add("operand/exile until nonland", "library order", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
