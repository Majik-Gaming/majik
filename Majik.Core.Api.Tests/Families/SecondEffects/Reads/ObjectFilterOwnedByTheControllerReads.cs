using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterOwnedByTheControllerReads : SecondEffectRead<ObjectFilter.OwnedByTheController>
{
    internal override ReadFlow Read(ObjectFilter.OwnedByTheController node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
