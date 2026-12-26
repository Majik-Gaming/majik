using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterWithCountersReads : SecondEffectRead<ObjectFilter.WithCounters>
{
    internal override ReadFlow Read(ObjectFilter.WithCounters node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
