using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterNotTheSourceReads : SecondEffectRead<ObjectFilter.NotTheSource>
{
    internal override ReadFlow Read(ObjectFilter.NotTheSource node, ref ReadContext read)
    {
        read.Exclude("CR 109.2, 400.7 (identity or zone membership)");
        return ReadFlow.Stop;
    }
}
