using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticAdditionalLandPlayDefCase : FrameCase<StaticAdditionalLandPlayDef>
{
    protected override StaticAdditionalLandPlayDef Make() => new();

    protected override Shown<BuiltAbility> Built(StaticAdditionalLandPlayDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticAdditionalLandPlayDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects,
            new ContinuousEffectDef(Selector.Source, [new LayerPart.Rule(new RuleChange.AdditionalLandPlay())],
                DurationDef.WhileAbilityExists)));
}
