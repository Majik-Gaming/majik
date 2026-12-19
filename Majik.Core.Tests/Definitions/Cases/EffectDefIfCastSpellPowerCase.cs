using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefIfCastSpellPowerCase : RecordCase<EffectDef.IfCastSpellPower>
{
    protected override EffectDef.IfCastSpellPower Make() =>
        new(new ObjectFilter.PowerCompared(4, AtLeast: true), new EffectDef.Draw(QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.IfCastSpellPower(new(5, AtLeast: true), new EffectDef.Draw(QuantityDef.Of(1))),
        new EffectDef.IfCastSpellPower(new(4, AtLeast: false), new EffectDef.Draw(QuantityDef.Of(1))),
        new EffectDef.IfCastSpellPower(new(4, AtLeast: true), new EffectDef.Draw(QuantityDef.Of(2))),
    ];
}
