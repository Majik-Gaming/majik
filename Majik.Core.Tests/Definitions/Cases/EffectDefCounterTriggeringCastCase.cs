using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCounterTriggeringCastCase : RecordCase<EffectDef.CounterTriggeringCast>
{
    protected override EffectDef.CounterTriggeringCast Make() => new();

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.CounterTriggeringCast(TargetingSpell: true, UnlessControllerDiscards: true),
        new EffectDef.CounterTriggeringCast(TargetingSpell: true, OrAbility: true),
        new EffectDef.CounterTriggeringCast(TargetingSpell: true, OrAbility: true, UnlessControllerPays: 2),
    ];
}
