using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHasCardSubtypeReads : SecondEffectRead<ObjectFilter.HasCardSubtype>
{
    internal override ReadFlow Read(ObjectFilter.HasCardSubtype node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
