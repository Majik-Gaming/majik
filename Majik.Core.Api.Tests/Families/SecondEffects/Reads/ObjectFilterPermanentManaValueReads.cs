using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterPermanentManaValueReads : SecondEffectRead<ObjectFilter.PermanentManaValue>
{
    internal override ReadFlow Read(ObjectFilter.PermanentManaValue node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
