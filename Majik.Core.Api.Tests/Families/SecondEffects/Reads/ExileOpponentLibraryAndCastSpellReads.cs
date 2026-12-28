using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileOpponentLibraryAndCastSpellReads : SecondEffectRead<EffectDef.ExileOpponentLibraryAndCastSpell>
{
    internal override ReadFlow Read(EffectDef.ExileOpponentLibraryAndCastSpell node, ref ReadContext read)
    {
        read.Add("operand/exiled batch", "other faces", ReadTime.Resolve);
        read.Add("operand/exiled batch", "additional price", ReadTime.Pay);
        read.Add("operand/exiled batch", "committed exile object", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
