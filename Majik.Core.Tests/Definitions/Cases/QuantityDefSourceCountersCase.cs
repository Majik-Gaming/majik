using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefSourceCountersCase : RecordCase<QuantityDef.SourceCounters>
{
    protected override QuantityDef.SourceCounters Make() => new(CounterType.Muster, "this enchantment");

    internal override IEnumerable<object> Different() =>
        [new QuantityDef.SourceCounters(CounterType.Rally, "this enchantment"), new QuantityDef.SourceCounters(CounterType.Muster, "it"),
            new QuantityDef.SourceCounters(CounterType.PlusOnePlusOne, "this creature") { XWording = true }];
}
