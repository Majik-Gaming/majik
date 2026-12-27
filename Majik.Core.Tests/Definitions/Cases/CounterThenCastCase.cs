using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CounterThenCastCase : RecordCase<EffectDef.CounterThenCast>
{
    protected override EffectDef.CounterThenCast Make() => new(new(0, ZoneType.Exile));
}
