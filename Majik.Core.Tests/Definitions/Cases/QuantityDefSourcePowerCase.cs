using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefSourcePowerCase : RecordCase<QuantityDef.SourcePower>
{
    protected override QuantityDef.SourcePower Make() => new("This creature");

    internal override IEnumerable<object> Different() => [new QuantityDef.SourcePower("This permanent")];
}
