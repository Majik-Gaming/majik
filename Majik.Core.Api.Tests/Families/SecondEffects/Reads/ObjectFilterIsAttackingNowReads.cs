using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsAttackingNowReads : SecondEffectRead<ObjectFilter.IsAttackingNow>
{
    internal override ReadFlow Read(ObjectFilter.IsAttackingNow node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
