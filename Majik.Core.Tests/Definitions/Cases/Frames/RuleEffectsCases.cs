using Majik.Core.Rules;
using Majik.Core.Cards.Types;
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

    // CR 509.1b: the pair rule of a blocking restriction. The blocking-pair family builds it from a printed line; it has no
    // definition form yet (the item's PR 2), so no generated card holds it.
    internal sealed class BlockPairRuleCase : NoGeneratedCardYetFrameCase<RuleEffects.BlockPairRule>
    {
        protected override RuleEffects.BlockPairRule Make() =>
            (RuleEffects.BlockPairRule)RuleEffects.CantBeBlockedBy(Selector.Source, ObjectFilter.PowerAtMost(2));
    }

    // CR 508.1c, 509.1b: the prohibitions of a creature's own static ability, with the condition on its selector: one
    // removable static ability, and one live rule of the permanent's own for each prohibition.
    internal sealed class ProhibitionRulesCase : FrameCase<RuleEffects.ProhibitionRules>
    {
        protected override RuleEffects.ProhibitionRules Make() => (RuleEffects.ProhibitionRules)RuleEffects.Prohibitions(
            Selector.SourceMatching(ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura))), CombatRestriction.CannotBeBlocked);

        protected override Shown<BuiltAbility> Built(RuleEffects.ProhibitionRules frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.ProhibitionRules frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, [.. frame.Definitions]));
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
