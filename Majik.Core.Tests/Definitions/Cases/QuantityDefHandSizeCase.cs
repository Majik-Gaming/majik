using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefHandSizeCase : RecordCase<QuantityDef.HandSize>
{
    protected override QuantityDef.HandSize Make() => new();
}
