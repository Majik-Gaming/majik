using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouHavePoisonReads : SecondEffectRead<ObjectFilter.YouHavePoison>
{
    internal override ReadFlow Read(ObjectFilter.YouHavePoison node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
