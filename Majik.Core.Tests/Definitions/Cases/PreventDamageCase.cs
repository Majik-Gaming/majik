using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPreventDamageCase : RecordCase<EffectDef.PreventDamage>
{
    protected override EffectDef.PreventDamage Make() => new(new Affected.Target(0), QuantityDef.Of(3));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PreventDamage(new Affected.Target(1), QuantityDef.Of(3)),
        new EffectDef.PreventDamage(new Affected.Target(0), QuantityDef.Of(2)),
        new EffectDef.PreventDamage(null, QuantityDef.Of(3), DamagedPlayers.You),
        new EffectDef.PreventDamage(new Affected.Target(0), QuantityDef.Of(3), CombatOnly: true),
    ];
}
