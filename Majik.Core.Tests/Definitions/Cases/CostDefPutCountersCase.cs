using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefPutCountersCase : RecordCase<CostDef.PutCounters>
{
    protected override CostDef.PutCounters Make() => new(CounterType.Page, 1, CounterRecipient.Source, "this artifact");

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Counter = CounterType.Oil },
        Make() with { Count = 2 },
        Make() with { PrintedReference = "this permanent" },
    ];
}
