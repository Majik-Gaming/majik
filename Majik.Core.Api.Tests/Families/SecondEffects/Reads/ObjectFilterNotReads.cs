using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterNotReads : SecondEffectRead<ObjectFilter.Not>
{
    internal override ReadFlow Read(ObjectFilter.Not node, ref ReadContext read)
    {
        read.Role += "/negated";
        return ReadFlow.Children;
    }
}
