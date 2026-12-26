using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CountedPowerToughnessDefReads : SecondEffectRead<CountedPowerToughnessDef>
{
    internal override ReadFlow Read(CountedPowerToughnessDef node, ref ReadContext read)
    {
        if (node.Power is Quantity.DistinctOf || node.Toughness is Quantity.DistinctOf)
            read.Time = ReadTime.Layers;
        return ReadFlow.Children;
    }
}
