using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHasCardSupertypeReads : SecondEffectRead<ObjectFilter.HasCardSupertype>
{
    internal override ReadFlow Read(ObjectFilter.HasCardSupertype node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
