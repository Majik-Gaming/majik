using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefEnergyCase : RecordCase<CostDef.Energy>
{
    protected override CostDef.Energy Make() => new(1);

    internal override IEnumerable<object> Different() => [new CostDef.Energy(2)];
}
