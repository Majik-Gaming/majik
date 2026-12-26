using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouHoldTheCrownReads : SecondEffectRead<ObjectFilter.YouHoldTheCrown>
{
    internal override ReadFlow Read(ObjectFilter.YouHoldTheCrown node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
