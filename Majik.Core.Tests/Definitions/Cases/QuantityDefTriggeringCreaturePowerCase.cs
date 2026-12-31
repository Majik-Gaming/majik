using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefTriggeringCreaturePowerCase : RecordCase<QuantityDef.TriggeringCreaturePower>
{
    protected override QuantityDef.TriggeringCreaturePower Make() => new();

    internal override IEnumerable<object> Different() => [new QuantityDef.TriggeringCreaturePower(SaysIts: true)];
}
