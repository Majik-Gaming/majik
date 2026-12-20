using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefGainControlCase : RecordCase<EffectDef.GainControl>
{
    protected override EffectDef.GainControl Make() => new(0);

    internal override IEnumerable<object> Different() => [new EffectDef.GainControl(1)];
}
