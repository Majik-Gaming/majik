using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CountedTapManaDefReads : SecondEffectRead<CountedTapManaDef>
{
    internal override ReadFlow Read(CountedTapManaDef node, ref ReadContext read)
    {
        if (node.Amount is QuantityDef.OpponentsAttackedThisTurn)
        {
            read.Add("operand/attack history", "departed opponent", ReadTime.Mana);
            return ReadFlow.Stop;
        }

        if (node.Amount is not QuantityDef.InView { Expression: Quantity.GreatestManaValueOf }) return ReadFlow.Children;
        read.Add("operand/count", "Controller", ReadTime.Mana);
        read.Add("operand/count", "ManaCost", ReadTime.Mana);
        read.Add("operand/count", "copy", ReadTime.Mana);
        return ReadFlow.Stop;
    }
}
