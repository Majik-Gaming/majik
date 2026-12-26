using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefCastManaSpentTotalReads : SecondEffectRead<QuantityDef.CastManaSpent.Total>
{
    internal override ReadFlow Read(QuantityDef.CastManaSpent.Total node, ref ReadContext read)
    {
        read.Add("operand/cast payment", "copy", ReadTime.Resolve);
        read.Add("operand/cast payment", "locked price", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
