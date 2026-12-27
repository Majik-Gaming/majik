using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCounterSpellCase : RecordCase<EffectDef.CounterSpell>
{
    protected override EffectDef.CounterSpell Make() => new(0);

    internal override IEnumerable<object> Different() => [new EffectDef.CounterSpell(1), new EffectDef.CounterSpell(0, ZoneType.Exile)];
}
