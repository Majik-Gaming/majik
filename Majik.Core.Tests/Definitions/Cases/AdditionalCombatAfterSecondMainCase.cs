using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AdditionalCombatAfterSecondMainCase : RecordCase<EffectDef.AdditionalCombatAfterSecondMain>
{
    protected override EffectDef.AdditionalCombatAfterSecondMain Make() => new(new Affected.CreaturesThatAttackedThisTurn());
}
