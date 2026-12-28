using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DiscoveredManaValueShortfallCase : RecordCase<QuantityDef.DiscoveredManaValueShortfall>
{
    protected override QuantityDef.DiscoveredManaValueShortfall Make() => new(10);

    internal override IEnumerable<object> Different() => [new QuantityDef.DiscoveredManaValueShortfall(2)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new QuantityDef.DiscoveredManaValueShortfall(-1))];
}
