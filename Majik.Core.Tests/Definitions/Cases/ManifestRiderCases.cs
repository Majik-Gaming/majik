using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefManifestTopCase : RecordCase<EffectDef.ManifestTop>
{
    protected override EffectDef.ManifestTop Make() => new();
}

internal sealed class EffectDefThenForTargetControllerCase : RecordCase<EffectDef.ThenForTargetController>
{
    protected override EffectDef.ThenForTargetController Make() =>
        new(0, new EffectDef.Exile(new Affected.Target(0)), new EffectDef.ManifestTop());

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Slot = 1 },
        Make() with { First = new EffectDef.Destroy(new Affected.Target(0)) },
        Make() with { Rider = new EffectDef.Draw(new QuantityDef.Fixed(1)) },
    ];
}
