using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefBodyArithmeticCase : RecordCase<QuantityDef.BodyArithmetic>
{
    protected override QuantityDef.BodyArithmetic Make() => new(new QuantityDef.TargetPower(0),
        new QuantityDef.TargetPower(0) { Toughness = true }, Difference: false);

    internal override IEnumerable<object> Different() => [Make() with { Difference = true }];
}
