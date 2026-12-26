using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterSourceIsAttachedReads : SecondEffectRead<ObjectFilter.SourceIsAttached>
{
    internal override ReadFlow Read(ObjectFilter.SourceIsAttached node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
