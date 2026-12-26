using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityGreatestManaValueOfReads : SecondEffectRead<Quantity.GreatestManaValueOf>
{
    internal override ReadFlow Read(Quantity.GreatestManaValueOf node, ref ReadContext read)
    {
        if (node.Selector is ZoneSelector { Zone: ZoneType.Battlefield })
        {
            read.Add("operand/count", "ManaCost", read.Time);
            read.Add("operand/count", "copy", read.Time);
            return ReadFlow.Children;
        }
        return ReadFlow.Children;
    }
}
