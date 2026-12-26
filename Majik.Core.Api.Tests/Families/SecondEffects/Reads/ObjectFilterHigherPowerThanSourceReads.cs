using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHigherPowerThanSourceReads : SecondEffectRead<ObjectFilter.HigherPowerThanSource>
{
    internal override ReadFlow Read(ObjectFilter.HigherPowerThanSource node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
