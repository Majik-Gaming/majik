using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefDiscardSelfCase : RecordCase<CostDef.DiscardSelf>
{
    protected override CostDef.DiscardSelf Make() => new();
}
