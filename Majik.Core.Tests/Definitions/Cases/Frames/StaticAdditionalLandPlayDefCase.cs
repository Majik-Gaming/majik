using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticAdditionalLandPlayDefCase : FrameCase<StaticAdditionalLandPlayDef>
{
    private static readonly CopyReading Allowance = new("its live additional land-play rules", (copy, _) =>
        copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.IsLive())
            .Select(DefinedEffects.RuleOf).OfType<RuleChange.AdditionalLandPlay>());

    protected override StaticAdditionalLandPlayDef Make() => new();

    protected override Shown<BuiltAbility> Built(StaticAdditionalLandPlayDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticAdditionalLandPlayDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Allowance, new RuleChange.AdditionalLandPlay()));
}
