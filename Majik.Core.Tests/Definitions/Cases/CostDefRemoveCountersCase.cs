using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefRemoveCountersCase : RecordCase<CostDef.RemoveCounters>
{
    protected override CostDef.RemoveCounters Make() => new(CounterType.Gold, 1, "this artifact");

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Counter = CounterType.Charge },
        Make() with { Count = 2 },
        Make() with { PrintedReference = "this permanent" },
    ];
}
