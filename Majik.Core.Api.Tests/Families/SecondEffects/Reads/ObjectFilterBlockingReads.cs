using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterBlockingReads : SecondEffectRead<ObjectFilter.Blocking>
{
    internal override ReadFlow Read(ObjectFilter.Blocking node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
