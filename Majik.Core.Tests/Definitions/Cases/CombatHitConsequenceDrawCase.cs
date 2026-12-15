using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CombatHitConsequenceDrawCase : RecordCase<CombatHitConsequence.Draw>
{
    internal override IEnumerable<object> Different() =>
    [
        new CombatHitConsequence.Draw(2),
    ];

    protected override CombatHitConsequence.Draw Make() => new CombatHitConsequence.Draw(1);
}
