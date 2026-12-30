using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GainChosenProtectionCase : RecordCase<EffectDef.GainChosenProtection>
{
    protected override EffectDef.GainChosenProtection Make() => new(new Affected.Target(0), ProtectionChoice.Color);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.GainChosenProtection(new Affected.Target(1), ProtectionChoice.Color),
        new EffectDef.GainChosenProtection(new Affected.Target(0), ProtectionChoice.ColorlessOrColor),
    ];
}
