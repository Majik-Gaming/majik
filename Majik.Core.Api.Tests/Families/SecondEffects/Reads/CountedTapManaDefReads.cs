using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CountedTapManaDefReads : SecondEffectRead<CountedTapManaDef>
{
    internal override ReadFlow Read(CountedTapManaDef node, ref ReadContext read)
    {
        if (node.Amount is not QuantityDef.OpponentsAttackedThisTurn) return ReadFlow.Children;
        read.Add("operand/attack history", "departed opponent", ReadTime.Mana);
        return ReadFlow.Stop;
    }
}
