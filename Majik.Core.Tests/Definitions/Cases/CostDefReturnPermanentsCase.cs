using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefReturnPermanentsCase : RecordCase<CostDef.ReturnPermanents>
{
    protected override CostDef.ReturnPermanents Make() => new(1, "a land");

    internal override IEnumerable<object> Different() =>
    [
        new CostDef.ReturnPermanents(2, "two lands"),
        new CostDef.ReturnPermanents(1, "an Elf"),
        new CostDef.ReturnPermanents(1, "an untapped Plains"),
        new CostDef.ReturnPermanents(1, "a non-Lair land"),
        new CostDef.ReturnPermanents(1, "another creature"),
        new CostDef.ReturnPermanents(1, "an enchantment", youControl: false),
    ];
}
