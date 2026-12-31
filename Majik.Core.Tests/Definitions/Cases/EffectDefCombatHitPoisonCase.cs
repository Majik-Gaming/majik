using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCombatHitPoisonCase : RecordCase<EffectDef.CombatHitPoison>
{
    protected override EffectDef.CombatHitPoison Make() => new();

    internal override IEnumerable<object> Different() => [new EffectDef.CombatHitPoison(Additional: true)];
}
