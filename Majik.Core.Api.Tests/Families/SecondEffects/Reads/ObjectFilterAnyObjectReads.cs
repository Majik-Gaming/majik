using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterAnyObjectReads : SecondEffectRead<ObjectFilter.AnyObject>
{
    internal override ReadFlow Read(ObjectFilter.AnyObject node, ref ReadContext read)
    {
        read.Exclude("CR 109.2, 400.7 (identity or zone membership)");
        return ReadFlow.Stop;
    }
}
