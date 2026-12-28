using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefGainEnergyCase : RecordCase<EffectDef.GainEnergy>
{
    protected override EffectDef.GainEnergy Make() => new(2);

    internal override IEnumerable<object> Different() => [new EffectDef.GainEnergy(4)];
}
