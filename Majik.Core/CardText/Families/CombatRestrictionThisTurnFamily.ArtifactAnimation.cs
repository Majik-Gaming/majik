using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed partial class CombatRestrictionThisTurnFamily
{
    internal const string AnimationPartition = "artifact-animation";
    private const string AnimationRider = " and can't be blocked this turn";

    private static ActivatedAbilityDef? ReadAnimationRider(CardEntity? card, string line)
    {
        if (!line.EndsWith(AnimationRider + ".", StringComparison.Ordinal)
            || ArtifactAnimationFamily.ReadFrame(card, line[..^(AnimationRider.Length + 1)] + ".") is not { } plain)
            return null;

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
                    Steps: [EffectDef.AnimateSelf animation, EffectDef.RestrictCombat { Who: Affected.ThisObject { PrintedReference: null } } rider],
                },
            }
            || frame.Timing != TimingDef.AnyTime || rider.Restrictions != RestrictCombatEffectFamily.Verbs[0].Restrictions)
            return null;

        var plain = new ActivatedAbilityDef(frame.Costs, default, animation, TimingDef.AnyTime);
        return ArtifactAnimationFamily.ReadFrame(null, ArtifactAnimationFamily.Render(plain)) == plain ? plain : null;
    }
}
