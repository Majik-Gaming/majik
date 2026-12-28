using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefAttackChosenPlayerThisCombatCase : RecordCase<EffectDef.AttackChosenPlayerThisCombat>
{
    protected override EffectDef.AttackChosenPlayerThisCombat Make() => new(Affected.ThisObject.ThisCreature);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.AttackChosenPlayerThisCombat(new Affected.Target(0))];

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new EffectDef.AttackChosenPlayerThisCombat(null!))];
}
