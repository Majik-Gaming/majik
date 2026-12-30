using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefSourceToughnessCase : RecordCase<QuantityDef.SourceToughness>
{
    protected override QuantityDef.SourceToughness Make() => new("its");
}
