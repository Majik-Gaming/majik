using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class QuantityDefOpponentsAttackedThisTurnReads : SecondEffectRead<QuantityDef.OpponentsAttackedThisTurn>
{
    internal override ReadFlow Read(QuantityDef.OpponentsAttackedThisTurn node, ref ReadContext read)
    {
        if (read.Role == "spell/cost filter") read.Add("spell/cost history", "distinct opponents attacked", ReadTime.Pay);
        return ReadFlow.Stop;
    }
}
