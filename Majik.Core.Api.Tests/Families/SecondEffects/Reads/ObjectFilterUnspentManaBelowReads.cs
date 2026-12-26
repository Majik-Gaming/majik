using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterUnspentManaBelowReads : SecondEffectRead<ObjectFilter.UnspentManaBelow>
{
    internal override ReadFlow Read(ObjectFilter.UnspentManaBelow node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}
