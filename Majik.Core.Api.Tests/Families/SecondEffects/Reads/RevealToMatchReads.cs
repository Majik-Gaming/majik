using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RevealToMatchReads : SecondEffectRead<EffectDef.RevealToMatch>
{
    internal override ReadFlow Read(EffectDef.RevealToMatch node, ref ReadContext read)
    {
        read.Add("operand/reveal until matching card", "library order", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
