using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsBlockedNowReads : SecondEffectRead<ObjectFilter.IsBlockedNow>
{
    internal override ReadFlow Read(ObjectFilter.IsBlockedNow node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
