using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHasNameReads : SecondEffectRead<ObjectFilter.HasName>
{
    internal override ReadFlow Read(ObjectFilter.HasName node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
