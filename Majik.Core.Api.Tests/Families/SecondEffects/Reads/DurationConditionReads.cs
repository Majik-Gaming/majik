using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class DurationConditionReads : SecondEffectRead<DurationCondition>
{
    internal override ReadFlow Read(DurationCondition node, ref ReadContext read)
    {
        read.Add(node.Object == DurationObject.Source ? "source/duration" : "operand/duration",
            node.State.ToString(), ReadTime.Expiry);
        return ReadFlow.Stop;
    }
}
