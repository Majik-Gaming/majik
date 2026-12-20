using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefTargetPowerCase : RecordCase<QuantityDef.TargetPower>
{
    protected override QuantityDef.TargetPower Make() => new(0);

    internal override IEnumerable<object> Different() => [new QuantityDef.TargetPower(1)];
}
