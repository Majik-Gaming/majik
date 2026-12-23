using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed partial class CombatRestrictionThisTurnFamily
{
    internal const string AnimationPartition = "artifact-animation";
    internal const string LandAnimationPartition = "land-animation";
    private const string AnimationRider = " and can't be blocked this turn";
    private const string LandAnimationRider = " It can't be blocked this turn";

    private static ActivatedAbilityDef? ReadAnimationRider(CardEntity? card, string line)
    {
        var plain = line.EndsWith(LandAnimationRider + ".", StringComparison.Ordinal)
            ? LandAnimationFamily.ReadFrame(card, line[..^(LandAnimationRider.Length + 1)])
            : line.EndsWith(AnimationRider + ".", StringComparison.Ordinal)
                ? ArtifactAnimationFamily.ReadFrame(card, line[..^(AnimationRider.Length + 1)] + ".")
                : null;
        // A rider after a duration-last land animation is a wording with no game.
        if (plain is null || plain.Effect is EffectDef.AnimateSelf { DurationLast: true }) return null;

        var restriction = new EffectDef.RestrictCombat(new Affected.ThisObject(), RestrictCombatEffectFamily.Verbs[0].Restrictions);
        return new ActivatedAbilityDef(plain.Costs, default,
            new EffectDef.Sequence(Seq.Of(plain.Effect, restriction)), TimingDef.AnyTime);
    }

    private static ActivatedAbilityDef? PlainAnimation(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                Costs: [CostDef.Mana], FlavorWord: null, Targets.Count: 0, ActivatedFrom: null, MaxSpeed: false, Boast: false,
                Effect: EffectDef.Sequence
                {
                    Steps: [EffectDef.AnimateSelf { DurationLast: false, AllCreatureTypes: false } animation, EffectDef.RestrictCombat { Who: Affected.ThisObject { PrintedReference: null }, Duration: null } rider],
                },
            }
            || frame.Timing != TimingDef.AnyTime || rider.Restrictions != RestrictCombatEffectFamily.Verbs[0].Restrictions)
            return null;

        var plain = new ActivatedAbilityDef(frame.Costs, default, animation, TimingDef.AnyTime);
        var sourceType = animation.RetainedType ?? CardType.Artifact;
        return FixedAnimationFamily.ReadFrame(null, FixedAnimationFamily.Render(plain), sourceType) == plain ? plain : null;
    }

    private static bool RetainsLand(ActivatedAbilityDef animation) =>
        animation.Effect is EffectDef.AnimateSelf { RetainedType: CardType.Land };
}
