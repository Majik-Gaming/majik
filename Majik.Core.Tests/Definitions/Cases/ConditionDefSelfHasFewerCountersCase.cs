using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefSelfHasFewerCountersCase : RecordCase<ConditionDef.SelfHasFewerCounters>
{
    protected override ConditionDef.SelfHasFewerCounters Make() => new(CounterType.Charge, 3, "this artifact");

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.SelfHasFewerCounters(CounterType.Page, 3, "this artifact"),
            new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 4, "this artifact"),
            new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 3)];
}
