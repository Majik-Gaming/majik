using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in RuleEffects (#6085, PR B).</summary>
internal static class RuleEffectsCases
{
    internal sealed class AdditionalBlocksCase : FrameCase<RuleEffects.BlockPermission>
    {
        protected override RuleEffects.BlockPermission Make() => (RuleEffects.BlockPermission)RuleEffects.AdditionalBlocks(Selector.Source, 1);

        // CR 611.3: one removable static ability, and a live permission on the rules (CR 613.11) of the permanent's own.
        protected override Shown<BuiltAbility> Built(RuleEffects.BlockPermission frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.BlockPermission frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, frame.Definition));
    }

    // The two below are private types a test cannot name: they are made through FrameDef.
    internal sealed class StaticGoadCase : NoGeneratedCardYetFrameCase<FrameDef>
    {
        protected override FrameDef Make() => RuleEffects.StaticGoad(Selector.AttachedTo);
    }

    internal sealed class StaticVentureLimitCase : NoGeneratedCardYetFrameCase<FrameDef>
    {
        protected override FrameDef Make() => RuleEffects.StaticVentureLimit();
    }
}
