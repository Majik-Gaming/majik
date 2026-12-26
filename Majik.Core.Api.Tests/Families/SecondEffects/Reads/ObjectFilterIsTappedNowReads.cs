using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsTappedNowReads : SecondEffectRead<ObjectFilter.IsTappedNow>
{
    internal override ReadFlow Read(ObjectFilter.IsTappedNow node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
