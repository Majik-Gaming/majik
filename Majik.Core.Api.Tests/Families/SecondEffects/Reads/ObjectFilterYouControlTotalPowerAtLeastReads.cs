using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouControlTotalPowerAtLeastReads : SecondEffectRead<ObjectFilter.YouControlTotalPowerAtLeast>
{
    internal override ReadFlow Read(ObjectFilter.YouControlTotalPowerAtLeast node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
