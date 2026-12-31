using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in LevelBandActivation (#6085, PR B).</summary>
internal static class LevelBandActivationCases
{
    internal sealed class LevelBandActivationCase : FrameCase<LevelBandActivation>
    {
        private static readonly CopyReading Gated = new("counter conditions of the copied level symbols",
            (copy, _) => copy.Abilities.OfType<ConditionalSelfGrant>().Where(grant => grant.ConditionFilter is not null)
                .Select(grant => (object?)grant.ConditionFilter));

        protected override Shown<BuiltAbility> Built(LevelBandActivation frame) =>
            Shown<BuiltAbility>.Of([BuiltAbility.Of<FrameBuildContext.StaticAbility>(),
                .. frame.Abilities.Select(_ => BuiltAbility.Of<ConditionalSelfGrant>(grant => grant.ConditionFilter, frame.InBand))]);

        protected override Shown<CopySighting> OnACopy(LevelBandActivation frame) => frame.Abilities.Count == 0
            ? Shown<CopySighting>.Nothing("the symbol has only its power/toughness box")
            : Shown<CopySighting>.Of(new CopySighting(Gated,
                [.. frame.Abilities.Select(_ => (object?)frame.InBand)]));

        protected override LevelBandActivation Make() => new LevelBandActivation(new PtEffects.Band(2, 4, 3, 3),
            Seq.Of<AbilityDef>(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), TimingDef.AnyTime)));
    }
}
