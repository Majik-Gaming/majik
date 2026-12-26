using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityLifeOfYouReads : SecondEffectRead<Quantity.LifeOfYou>
{
    internal override ReadFlow Read(Quantity.LifeOfYou node, ref ReadContext read)
    {
        read.ExcludePlayerOnly();
        return ReadFlow.Stop;
    }
}
