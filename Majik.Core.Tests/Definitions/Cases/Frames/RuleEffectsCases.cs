using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;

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

    // CR 509.1b: the same pair rule used by creatures themselves and by Auras on a host.
    internal sealed class BlockPairRuleCase : FrameCase<RuleEffects.BlockPairRule>
    {
        protected override RuleEffects.BlockPairRule Make() =>
            (RuleEffects.BlockPairRule)RuleEffects.CantBeBlockedExceptBy(
                Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)), ObjectFilter.Is(CardSubtype.Wall));

        protected override Shown<BuiltAbility> Built(RuleEffects.BlockPairRule frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.BlockPairRule frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, frame.Definition));
    }

    internal sealed class EnchantCreatureCase : FrameCase<EnchantCreatureFamily.EnchantCreatureDef>
    {
        private static readonly string[] Words = [.. Enum.GetValues<EnchantCreatureFamily.Host>()
            .Select(host => new EnchantCreatureFamily.EnchantCreatureDef(host).Words)];
        private static readonly CopyReading Enchant = new("its enchant ability",
            (copy, _) => Words.Where(copy.HasEffectiveKeyword), eachOnce: true);

        protected override EnchantCreatureFamily.EnchantCreatureDef Make() => new();

        protected override Shown<BuiltAbility> Built(EnchantCreatureFamily.EnchantCreatureDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(keyword => keyword.Keyword, frame.Words));

        protected override Shown<CopySighting> OnACopy(EnchantCreatureFamily.EnchantCreatureDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(Enchant, frame.Words));
    }

    // CR 508.1c, 611.3a: one static ability, a rule between the attacker and what it attacks, live on a copy (CR 707.2).
    internal sealed class StaticAttackRuleCase : FrameCase<RuleEffects.StaticAttackRule>
    {
        protected override RuleEffects.StaticAttackRule Make() =>
            (RuleEffects.StaticAttackRule)RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, ObjectFilter.Any);

        protected override Shown<BuiltAbility> Built(RuleEffects.StaticAttackRule frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.StaticAttackRule frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, frame.Definition));
    }

    internal sealed class StaticCombatRuleCase : FrameCase<RuleEffects.StaticCombatRule>
    {
        protected override RuleEffects.StaticCombatRule Make() => (RuleEffects.StaticCombatRule)RuleEffects.StaticCombatRestrictions(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)), CombatRestriction.CannotAttack, CombatRestriction.CannotBlock);

        internal override IEnumerable<object> Different() =>
            [Make() with { Characteristics = Seq.Of<LayerPart>(new LayerPart.PtModify(PtFormula.Of(1, 1))) }];

        protected override Shown<BuiltAbility> Built(RuleEffects.StaticCombatRule frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.StaticCombatRule frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects,
                frame.Changes.Select(change => (object?)new ContinuousEffectDef(
                    frame.Affects, [new LayerPart.Rule(change)], DurationDef.WhileAbilityExists)).ToArray()));
    }

    internal sealed class StaticGoadCase : FrameCase<RuleEffects.GoadDesignation>
    {
        protected override RuleEffects.GoadDesignation Make() =>
            RuleEffects.StaticGoad(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), (1, 0));

        protected override Shown<BuiltAbility> Built(RuleEffects.GoadDesignation frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(RuleEffects.GoadDesignation frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, frame.Definition));
    }

    internal sealed class StaticVentureLimitCase : NoGeneratedCardYetFrameCase<FrameDef>
    {
        protected override FrameDef Make() => RuleEffects.StaticVentureLimit();
    }
}
