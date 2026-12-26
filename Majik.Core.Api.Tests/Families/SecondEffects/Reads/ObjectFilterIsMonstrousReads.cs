using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsMonstrousReads : SecondEffectRead<ObjectFilter.IsMonstrous>
{
    internal override ReadFlow Read(ObjectFilter.IsMonstrous node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
