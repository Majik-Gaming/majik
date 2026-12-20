using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class FirstAttacksSelfCase : RecordCase<TriggerDef.FirstAttacksSelf>
{
    protected override TriggerDef.FirstAttacksSelf Make() => new();
}

internal sealed class AttackingMostLifePlayerCase : RecordCase<ConditionDef.AttackingMostLifePlayer>
{
    protected override ConditionDef.AttackingMostLifePlayer Make() => new();
}

internal sealed class AdditionalCombatCase : RecordCase<EffectDef.AdditionalCombat>
{
    protected override EffectDef.AdditionalCombat Make() => new();
}
