using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterDevotionBelowReads : SecondEffectRead<ObjectFilter.DevotionBelow>
{
    internal override ReadFlow Read(ObjectFilter.DevotionBelow node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
