using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSelfCounterStateCase : RecordCase<TriggerDef.SelfCounterState>
{
    protected override TriggerDef.SelfCounterState Make() => new(CounterType.Page, 4, "this artifact");
}
