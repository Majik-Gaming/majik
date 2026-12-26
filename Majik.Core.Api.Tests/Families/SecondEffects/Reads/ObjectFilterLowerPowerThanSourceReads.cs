using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterLowerPowerThanSourceReads : SecondEffectRead<ObjectFilter.LowerPowerThanSource>
{
    internal override ReadFlow Read(ObjectFilter.LowerPowerThanSource node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
