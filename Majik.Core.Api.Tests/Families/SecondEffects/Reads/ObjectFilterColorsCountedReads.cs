using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterColorsCountedReads : SecondEffectRead<ObjectFilter.ColorsCounted>
{
    internal override ReadFlow Read(ObjectFilter.ColorsCounted node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
