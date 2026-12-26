using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityCountOfReads : SecondEffectRead<Quantity.CountOf>
{
    internal override ReadFlow Read(Quantity.CountOf node, ref ReadContext read)
    {
        read.Role = "operand/count";
        return ReadFlow.Children;
    }
}
