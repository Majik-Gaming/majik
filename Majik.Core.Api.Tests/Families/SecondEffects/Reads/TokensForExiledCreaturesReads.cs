using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TokensForExiledCreaturesReads : SecondEffectRead<EffectDef.TokensForExiledCreatures>
{
    internal override ReadFlow Read(EffectDef.TokensForExiledCreatures node, ref ReadContext read)
    {
        read.Add("operand/committed exile", "zone replacement", ReadTime.Resolve);
        read.Add("operand/committed exile", "last controller", ReadTime.Resolve);
        read.Add("operand/committed exile", "was a creature", ReadTime.Resolve);
        read.Add("operand/committed exile", "spell copy", ReadTime.Resolve);
        read.Add("operand/exile token creator", "departed player", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
