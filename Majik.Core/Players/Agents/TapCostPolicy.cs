using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Which permanents a bot taps for a tap cost (<see cref="ChoiceRequest.Tap"/>),
/// shared by every bot: a noncreature or a creature that can't attack this turn
/// first, then the weakest; for a power total, none that is not needed.
/// </summary>
public static class TapCostPolicy
{
    internal static bool HasCountedTap(IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame }) return false;
        for (var i = 0; i < frame.Costs.Count; i++)
            if (frame.Costs[i] is CostDef.TapPermanents) return true;
        return false;
    }

    // A temporary combat bonus must still have a combatant to help after paying.
    // Before attacks keep the creatures that could attack. On defense wait until
    // blocks are declared (CR 509.1h). Tapping a blocker then does not remove it.
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        if (StationPolicy.ShipOf(ability) is { } ship) return StationPolicy.Payer(ship, ability, game) is not null;
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent source } activation
            || frame.Effect is not (EffectDef.ModifyPt or EffectDef.GrantKeywords
                or EffectDef.RestrictCombat { Restrictions: [CombatRestriction.CannotBeBlocked] })
            || !HasCountedTap(activation))
            return true;

        return HelpsInCombat(activation, frame, source, game);
    }

    private static bool HelpsInCombat(ActivatedAbility activation, ActivatedAbilityDef frame, Permanent source, GameContext game)
    {
        var beforeAttacks = game.CurrentPhase is StepStateType.PreCombatMain or StepStateType.BeginningOfCombat;
        if (game.CurrentPhase != StepStateType.DeclareBlockers
            && (game.Self != game.ActivePlayer || !beforeAttacks && game.CurrentPhase != StepStateType.DeclareAttackers))
            return false;
        if (game.CurrentPhase == StepStateType.DeclareBlockers
            && frame.Effect is EffectDef.RestrictCombat or EffectDef.GrantKeywords { Keywords: [{ Name: "Flying" }] })
            return false;

        if (beforeAttacks)
        {
            var tap = activation.Costs.OfType<TapUntappedPermanentsCost>().First();
            if (tap.EligibleToTap(game.Self).Count(p => Keeps(p) == 0) < tap.Requirement.Count) return false;
        }

        var effects = game.Self.Game?.Services.Effects;
        bool Benefits(Permanent creature)
        {
            if (creature.Controller != game.Self) return false;
            if (frame.Effect is EffectDef.GrantKeywords grant
                && grant.Keywords.All(k => CombatAbilities.HasKeyword(creature, k.Name))) return false;
            if (frame.Effect is EffectDef.RestrictCombat
                && effects?.HasRestriction(creature, CombatRestriction.CannotBeBlocked) == true) return false;
            return beforeAttacks
                ? CombatDeclarationRules.AttackerReason(creature, game.Self, effects) is null
                : game.Combat?.IsAttackingOrBlocking(creature) == true;
        }

        return frame.Targets.Count == 0 ? Benefits(source)
            : ActivationTargetPreview.Single(activation, game, effects)?.LegalCandidates.OfType<Permanent>().Any(Benefits) == true;
    }

    /// <summary>As <see cref="TryChoose(ChoiceRequest, out IReadOnlyList{object})"/>, but a tap whose creature's
    /// power counts (station) is judged against the game (<see cref="StationPolicy"/>).</summary>
    public static bool TryChoose(GameContext? game, ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Some prompts are asked with no context; none of those is a station cost.
        if (game is not null && request.Tap?.PowerCountsFor is { } ship
            && StationPolicy.Pick(ship, game, (request.Candidates ?? Array.Empty<object>()).OfType<Permanent>()) is { } pays)
        {
            answer = [pays];
            return true;
        }

        return TryChoose(request, out answer);
    }

    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        answer = Array.Empty<object>();
        if (request.Tap is not { } requirement) return false;

        var cheapest = (request.Candidates ?? Array.Empty<object>()).OfType<Permanent>()
            .OrderBy(Keeps)
            .ThenBy(p => p.GetEffectivePower() + p.GetEffectiveToughness())
            .ToList();
        if (requirement.TotalPower is not { } needed)
        {
            answer = cheapest.Take(requirement.Count).Cast<object>().ToList();
            return true;
        }

        var picks = new List<Permanent>();
        foreach (var p in cheapest.Where(p => p.GetEffectivePower() > 0))
        {
            if (picks.Sum(x => x.GetEffectivePower()) >= needed) break;
            picks.Add(p);
        }
        // Drop what turned out to be surplus, the most valuable first.
        foreach (var p in Enumerable.Reverse(picks).ToList())
        {
            if (picks.Sum(x => x.GetEffectivePower()) - p.GetEffectivePower() >= needed) picks.Remove(p);
        }
        // Not reachable the cheap way: the fewest that pay.
        answer = requirement.Refusal(picks) is null
            ? picks.Cast<object>().ToList()
            : (requirement.Fewest(cheapest) ?? cheapest).Cast<object>().ToList();
        return true;
    }

    // 0 = tapping it costs no attack: not a creature, or one that arrived this turn without haste.
    private static int Keeps(Permanent p) =>
        !p.IsEffectivelyCreature() || p.HasSummoningSickness && !CombatAbilities.HasHaste(p) ? 0 : 1;
}
