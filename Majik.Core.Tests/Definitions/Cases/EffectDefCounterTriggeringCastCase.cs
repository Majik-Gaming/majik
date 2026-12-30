using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCounterTriggeringCastCase : RecordCase<EffectDef.CounterTriggeringCast>
{
    protected override EffectDef.CounterTriggeringCast Make() => new();
}
