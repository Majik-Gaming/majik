using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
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

    internal sealed class StaticAttackRuleCase : NoGeneratedCardYetFrameCase<RuleEffects.StaticAttackRule>
    {
        protected override RuleEffects.StaticAttackRule Make() =>
            (RuleEffects.StaticAttackRule)RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, ObjectFilter.Any);
    }

    internal sealed class StaticCombatRuleCase : FrameCase<RuleEffects.StaticCombatRule>
    {
        protected override RuleEffects.StaticCombatRule Make() => (RuleEffects.StaticCombatRule)RuleEffects.StaticCombatRestrictions(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)), CombatRestriction.CannotAttack, CombatRestriction.CannotBlock);

        protected override Shown<BuiltAbility> Built(RuleEffects.StaticCombatRule frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.StaticCombatRule frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects,
                frame.Changes.Select(change => (object?)new ContinuousEffectDef(
                    frame.Affects, [new LayerPart.Rule(change)], DurationDef.WhileAbilityExists)).ToArray()));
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
