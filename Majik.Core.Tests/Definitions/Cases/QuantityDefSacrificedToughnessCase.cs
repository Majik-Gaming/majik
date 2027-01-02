using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefSacrificedToughnessCase : RecordCase<QuantityDef.SacrificedToughness>
{
    protected override QuantityDef.SacrificedToughness Make() => new();

    internal override IEnumerable<object> Different() => [new QuantityDef.SacrificedToughness(SaysIts: true)];
}
