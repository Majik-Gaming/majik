using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefPlayerCountCase : RecordCase<ConditionDef.PlayerCount>
{
    protected override ConditionDef.PlayerCount Make() => new(ConditionDef.CountSubject.TheOpposingPlayer,
        ConditionDef.CountMeasure.Hand, ConditionDef.CountComparison.AtLeast, 4);

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.PlayerCount(ConditionDef.CountSubject.You, ConditionDef.CountMeasure.Life,
            ConditionDef.CountComparison.AtMost, 10)];
}
