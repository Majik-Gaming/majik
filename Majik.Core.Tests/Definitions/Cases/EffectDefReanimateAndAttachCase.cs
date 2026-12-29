using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReanimateAndAttachCase : RecordCase<EffectDef.ReanimateAndAttach>
{
    protected override EffectDef.ReanimateAndAttach Make() => new();

    internal override IEnumerable<object> Different() => [new EffectDef.ReanimateAndAttach(Tapped: true),
        new EffectDef.ReanimateAndAttach(TargetSlot: 0)];
}
