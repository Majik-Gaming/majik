using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CostAmountOpponentsAttackedThisTurnReads : SecondEffectRead<CostAmount.OpponentsAttackedThisTurn>
{
    internal override ReadFlow Read(CostAmount.OpponentsAttackedThisTurn node, ref ReadContext read)
    {
        read.Add("spell/cost history", "distinct opponents attacked", ReadTime.Pay);
        return ReadFlow.Stop;
    }
}
