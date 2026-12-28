using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CastManaSpentColorsCase : RecordCase<QuantityDef.CastManaSpent.Colors>
{
    protected override QuantityDef.CastManaSpent.Colors Make() => new();
}

internal sealed class CastManaSpentTotalCase : RecordCase<QuantityDef.CastManaSpent.Total>
{
    protected override QuantityDef.CastManaSpent.Total Make() => new();
}

internal sealed class CastManaSpentOfColorCase : RecordCase<QuantityDef.CastManaSpent.OfColor>
{
    protected override QuantityDef.CastManaSpent.OfColor Make() => new(ManaColor.Colorless);
    internal override IEnumerable<object> Different() => [new QuantityDef.CastManaSpent.OfColor(ManaColor.Blue)];
}

internal sealed class CastManaSpentMostOfAColorCase : RecordCase<QuantityDef.CastManaSpent.MostOfAColor>
{
    protected override QuantityDef.CastManaSpent.MostOfAColor Make() => new();
}
