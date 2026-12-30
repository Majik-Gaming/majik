using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ChooseFromRevealedHandReads : SecondEffectRead<EffectDef.ChooseFromRevealedHand>
{
    internal override ReadFlow Read(EffectDef.ChooseFromRevealedHand node, ref ReadContext read)
    {
        read.Add("operand/revealed hand", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
