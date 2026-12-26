using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefOpponentsAttackedThisTurnReads : SecondEffectRead<QuantityDef.OpponentsAttackedThisTurn>
{
    internal override ReadFlow Read(QuantityDef.OpponentsAttackedThisTurn node, ref ReadContext read)
    {
        if (read.Role == "target ceiling")
        {
            read.Add(read.Role, "departed opponent", read.Time);
            return ReadFlow.Stop;
        }
        return ReadFlow.Children;
    }
}
