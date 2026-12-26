using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefFixedReads : SecondEffectRead<QuantityDef.Fixed>
{
    internal override ReadFlow Read(QuantityDef.Fixed node, ref ReadContext read)
    {
        read.Exclude("CR 107.1, 608.2h (value fixed)");
        return ReadFlow.Stop;
    }
}
