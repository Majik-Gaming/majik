using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefTriggeringCreatureToughnessCase : RecordCase<QuantityDef.TriggeringCreatureToughness>
{
    protected override QuantityDef.TriggeringCreatureToughness Make() => new();

    internal override IEnumerable<object> Different() => [new QuantityDef.TriggeringCreatureToughness(SaysIts: true)];
}
