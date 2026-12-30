using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class FirstAttacksSelfCase : RecordCase<TriggerDef.FirstAttacksSelf>
{
    protected override TriggerDef.FirstAttacksSelf Make() => new();
    internal override IEnumerable<object> Different() => [new TriggerDef.FirstAttacksSelf("this creature")];
}

internal sealed class AttackingMostLifePlayerCase : RecordCase<ConditionDef.AttackingMostLifePlayer>
{
    protected override ConditionDef.AttackingMostLifePlayer Make() => new();
}

internal sealed class AdditionalCombatCase : RecordCase<EffectDef.AdditionalCombat>
{
    protected override EffectDef.AdditionalCombat Make() => new();
    internal override IEnumerable<object> Different() => [new EffectDef.AdditionalCombat(CombatAndMainAfterThisMain: true)];
}

internal sealed class AttackedWithTotalPowerCase : RecordCase<ConditionDef.AttackedWithTotalPower>
{
    protected override ConditionDef.AttackedWithTotalPower Make() => new(6);
}
