using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsAttackingAloneReads : SecondEffectRead<ObjectFilter.IsAttackingAlone>
{
    internal override ReadFlow Read(ObjectFilter.IsAttackingAlone node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
