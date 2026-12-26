using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterControlledByYouReads : SecondEffectRead<ObjectFilter.ControlledByYou>
{
    internal override ReadFlow Read(ObjectFilter.ControlledByYou node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
