using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefExileSelfCase : RecordCase<CostDef.ExileSelf>
{
    protected override CostDef.ExileSelf Make() => new("this artifact");

    internal override IEnumerable<object> Different() => [new CostDef.ExileSelf("this creature")];
}
