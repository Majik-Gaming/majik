using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterToughnessComparedReads : SecondEffectRead<ObjectFilter.ToughnessCompared>
{
    internal override ReadFlow Read(ObjectFilter.ToughnessCompared node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
