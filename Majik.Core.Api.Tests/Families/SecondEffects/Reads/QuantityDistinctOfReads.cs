using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDistinctOfReads : SecondEffectRead<Quantity.DistinctOf>
{
    internal override ReadFlow Read(Quantity.DistinctOf node, ref ReadContext read)
    {
        if (node.Measure == Quantity.DistinctMeasure.Name)
        {
            read.Role = "operand/count";
            read.Add(read.Role, "Name", read.Time);
            read.Add(read.Role, "copy", read.Time);
            return ReadFlow.Children;
        }
        return ReadFlow.Children;
    }
}
