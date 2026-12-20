using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefScaledCase : RecordCase<QuantityDef.Scaled>
{
    protected override QuantityDef.Scaled Make() => new(QuantityDef.AnnouncedX, 4);

    internal override IEnumerable<object> Different() =>
        [new QuantityDef.Scaled(QuantityDef.AnnouncedX, 5), new QuantityDef.Scaled(QuantityDef.Of(2), 4)];
}
