using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPreventDividedDamageCase : RecordCase<EffectDef.PreventDividedDamage>
{
    protected override EffectDef.PreventDividedDamage Make() => new(0, new QuantityDef.Fixed(5));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.PreventDividedDamage(1, new QuantityDef.Fixed(5)), new EffectDef.PreventDividedDamage(0, new QuantityDef.Fixed(4))];
}

internal sealed class AffectedSharingAColorCase : RecordCase<Affected.SharingAColor>
{
    protected override Affected.SharingAColor Make() => new(0);

    internal override IEnumerable<object> Different() => [new Affected.SharingAColor(1)];
}
