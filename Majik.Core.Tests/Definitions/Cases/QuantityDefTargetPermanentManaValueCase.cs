using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefTargetPermanentManaValueCase : RecordCase<QuantityDef.TargetPermanentManaValue>
{
    protected override QuantityDef.TargetPermanentManaValue Make() => new(0);
}
