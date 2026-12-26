using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterExactPtReads : SecondEffectRead<ObjectFilter.ExactPt>
{
    internal override ReadFlow Read(ObjectFilter.ExactPt node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
