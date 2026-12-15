using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CombatHitConsequencePlusOnePlusOneCounterCase : RecordCase<CombatHitConsequence.PlusOnePlusOneCounter>
{
    protected override CombatHitConsequence.PlusOnePlusOneCounter Make() => new CombatHitConsequence.PlusOnePlusOneCounter();
}
