using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Services;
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
        var beforeAttacks = game.CanPrepareForCombat;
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

        return TryChoose(request, game, out answer);
    }

    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer) =>
        TryChoose(request, game: null, out answer);

    private static bool TryChoose(ChoiceRequest request, GameContext? game, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        answer = Array.Empty<object>();
        if (request.Tap is not { } requirement) return false;

        IEnumerable<Permanent> candidates = (request.Candidates ?? Array.Empty<object>()).OfType<Permanent>();
        if (requirement.IsAnyNumber && request.Chooser is { } chooser)
        {
            var eligible = candidates.ToList();
            answer = requirement.NoBenefit ? []
                : requirement.WinningCount is { } win && eligible.Count >= win ? eligible
                : SpareForResolution(chooser, eligible);
            return true;
        }

        if (requirement.Resolving && request.Chooser is { } payer
            && SpareForResolution(payer, candidates) is { } spare && spare.Count >= requirement.Count)
            candidates = spare;
        if (requirement.PreserveBlockers && request.Chooser is { } caster
            && SpareForResolution(caster, candidates) is { } available && requirement.Fewest(available) is not null)
            candidates = available;
        var cheapest = candidates.OrderBy(Keeps)
            .ThenBy(p => game is null ? 0 : CastJudge.RecurringDrawTapCost(game, p))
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

    // Use the same public combat information at consent and at the tap choice. Once blockers are declared,
    // tapping a blocker does not undo its block (CR 509.1g, 506.4b).
    internal static IReadOnlyList<Permanent> SpareForResolution(Player payer, IEnumerable<Permanent> eligible)
    {
        if (payer.Game is not { } game) return eligible.ToList();
        var combat = game.Combat;
        var active = game.Services.Effects.ActivePlayer;
        var turns = ApnapOrdering.Players(game.Players, active);
        var futureOpponents = turns.Skip(1);
        if (!ReferenceEquals(active, payer))
            futureOpponents = futureOpponents.TakeWhile(player => player != payer);

        IEnumerable<Permanent> incoming = combat is { BlockersDeclared: false }
            ? combat.AttackingCreatures(payer) : [];
        if (active is not null && active != payer && AdditionalCombatQueue.CombatAhead(game, game.CurrentStep))
            incoming = incoming.Concat(active.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Where(p => BlockLegality.CanAttack(p, out _)));
        var threats = incoming.Concat(futureOpponents.Where(opponent => !opponent.HasLost)
                .SelectMany(opponent => opponent.Zones.Battlefield.GetCards().Creatures())
                .Where(p => !BlockLegality.DefenderStopsAttack(p)))
            .Where(p => OpponentThreat.AttackDamage(p) > 0).ToArray();

        var candidates = eligible.Where(p => combat?.IsAttacking(p) != true).ToList();
        if (threats.Length == 0) return candidates;

        // Use a creature the offer could not take before reserving a candidate. The same blocker cannot
        // cover two threats in an ordinary declaration (CR 509.1a).
        var canTap = candidates.ToHashSet();
        var blockers = payer.Zones.Battlefield.GetCards().Creatures()
            .Where(p => !p.IsTapped && combat?.IsAttacking(p) != true)
            .OrderBy(canTap.Contains).ThenByDescending(p => p.GetEffectiveToughness()).ToList();
        foreach (var attacker in threats.OrderByDescending(OpponentThreat.AttackDamage))
        {
            var minimum = CombatDeclarationRules.MinBlockers(attacker);
            var needed = blockers.Where(p => BlockLegality.CanBlock(p, attacker, null)).Take(minimum).ToArray();
            if (needed.Length < minimum) continue;
            foreach (var blocker in needed) blockers.Remove(blocker);
            canTap.ExceptWith(needed);
        }
        return candidates.Where(canTap.Contains).ToList();
    }

    // 0 = tapping it costs no attack: not a creature, or one that arrived this turn without haste.
    private static int Keeps(Permanent p) =>
        !p.IsEffectivelyCreature() || p.HasSummoningSickness && !CombatAbilities.HasHaste(p) ? 0 : 1;
}
