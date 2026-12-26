using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterSourceCountersReads : SecondEffectRead<ObjectFilter.SourceCounters>
{
    internal override ReadFlow Read(ObjectFilter.SourceCounters node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
