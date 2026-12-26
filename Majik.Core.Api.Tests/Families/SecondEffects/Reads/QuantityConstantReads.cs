using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityConstantReads : SecondEffectRead<Quantity.Constant>
{
    internal override ReadFlow Read(Quantity.Constant node, ref ReadContext read)
    {
        read.Exclude("CR 107.1, 608.2h (value fixed)");
        return ReadFlow.Stop;
    }
}
