using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHasColorReads : SecondEffectRead<ObjectFilter.HasColor>
{
    internal override ReadFlow Read(ObjectFilter.HasColor node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
