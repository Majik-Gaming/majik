using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TargetHandSizeCase : RecordCase<QuantityDef.TargetHandSize>
{
    protected override QuantityDef.TargetHandSize Make() => new(0);

    internal override IEnumerable<object> Different() => [new QuantityDef.TargetHandSize(2)];
}
