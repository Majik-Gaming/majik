using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    /// <summary>The public spell in the current cast when the target slot helps its recipient.</summary>
    public static ICard? HelpfulSpellBeingAimed(GameContext game, TargetRequest? request)
    {
        if (request is null || request.CopyRetarget is not null ||
            game.Stack.LatestCastBy(game.Self) is not { Card: var card }) return null;

        return TargetEffect.OfSpell(card, request, request.RequirementIndex, request.RequirementCount).Polarity
            == TargetPolarity.Beneficial ? card : null;
    }

    /// <summary>CR 601.2c, 603.2c: aiming a beneficial spell at its own heroic creature can earn one extra effect.</summary>
    public static int CastTargetReward(ICard? spell, Player you, TargetRequest? request, object candidate)
    {
        if (spell is null || candidate is not Permanent { IsPresentOnBattlefield: true } permanent
            || !ReferenceEquals(permanent.Controller, you)) return 0;

        var reward = 0;
        var abilities = permanent.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility { Definition: {
                    If: null, When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: var kind,
                        TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.Matching { Source: not null } targets }
                } } trigger || !trigger.IsActiveFace()
                || (kind is not null && !Triggers.CastMatches(spell, kind))) continue;
            if (targets.Cardinality is TriggerDef.SpellCast.TargetCardinality.Only or TriggerDef.SpellCast.TargetCardinality.OnlyASingle
                && request is not { RequirementCount: 1, MaxTargets: 1 }) continue;
            reward += 20;
        }

        return reward;
    }
}
