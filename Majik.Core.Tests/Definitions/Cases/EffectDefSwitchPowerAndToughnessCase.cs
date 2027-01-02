using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefSwitchPowerAndToughnessCase : RecordCase<EffectDef.SwitchPowerAndToughness>
{
    protected override EffectDef.SwitchPowerAndToughness Make() =>
        new(new Affected.Target(0), DurationDef.UntilEndOfTurn);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.SwitchPowerAndToughness(new Affected.ThisObject("this creature"), DurationDef.UntilEndOfTurn),
        new EffectDef.SwitchPowerAndToughness(new Affected.Target(0), DurationDef.Indefinite),
    ];
}
