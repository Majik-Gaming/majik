using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CountedManaCase : RecordCase<CostDef.CountedMana>
{
    protected override CostDef.CountedMana Make() => new(QuantityDef.AnnouncedX);

    internal override IEnumerable<object> Different() =>
        [new CostDef.CountedMana(QuantityDef.AnnouncedX, 2), new CostDef.CountedMana(new QuantityDef.TargetSpellManaValue(0))];
}

internal sealed class StackTargetControllerCase : RecordCase<Affected.StackTargetController>
{
    protected override Affected.StackTargetController Make() => new(0);

    internal override IEnumerable<object> Different() => [new Affected.StackTargetController(1)];
}

internal sealed class TargetSpellManaValueCase : RecordCase<QuantityDef.TargetSpellManaValue>
{
    protected override QuantityDef.TargetSpellManaValue Make() => new(0);

    internal override IEnumerable<object> Different() => [new QuantityDef.TargetSpellManaValue(1)];
}
