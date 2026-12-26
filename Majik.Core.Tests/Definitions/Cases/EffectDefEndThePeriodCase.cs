using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefEndThePeriodCase : RecordCase<EffectDef.EndThePeriod>
{
    protected override EffectDef.EndThePeriod Make() => new(EndedPeriod.CombatPhase, May: true);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.EndThePeriod(EndedPeriod.Turn, May: true), new EffectDef.EndThePeriod(EndedPeriod.CombatPhase)];
}
