using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefCountersPutThisWayCase : RecordCase<ConditionDef.CountersPutThisWay>
{
    protected override ConditionDef.CountersPutThisWay Make() => new(CounterType.PlusOnePlusOne, 2);

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.CountersPutThisWay(CounterType.MinusOneMinusOne, 2),
         new ConditionDef.CountersPutThisWay(CounterType.PlusOnePlusOne, 3)];
}
