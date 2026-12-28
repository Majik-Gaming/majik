using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefDoubleCountersCase : RecordCase<EffectDef.DoubleCounters>
{
    protected override EffectDef.DoubleCounters Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DoubleCounters(new Affected.Target(1)),
        new EffectDef.DoubleCounters(new Affected.Target(0), CounterType.PlusOnePlusOne),
        new EffectDef.DoubleCounters(new Affected.Target(0)) { EarlierTarget = EffectDef.DoubleCounters.PreviousTarget.It },
    ];
}
