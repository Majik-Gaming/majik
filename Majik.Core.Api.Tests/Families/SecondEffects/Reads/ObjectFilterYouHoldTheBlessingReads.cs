using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouHoldTheBlessingReads : SecondEffectRead<ObjectFilter.YouHoldTheBlessing>
{
    internal override ReadFlow Read(ObjectFilter.YouHoldTheBlessing node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
