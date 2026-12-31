using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Compares the base attack, no attack and each legal lone attacker using the public declaration (CR 506.5, 508.3).</summary>
internal sealed class DeclaredGroupValue : CombatForecastRule
{
    internal static DeclaredGroupValue Instance { get; } = new();

    internal override bool ValuesDeclaration => true;

    internal override void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally) { }

    internal override int DeclarationValue(TriggeredAbility trigger, Player actor,
        IReadOnlyList<AttackerDeclaration> attacks, Dictionary<object, int> targets)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source
            || trigger.Definition is not { } ability) return 0;
        if (ability.When is TriggerDef.AttacksAlone alone)
        {
            if (attacks.Count != 1) return 0;
            var (attacker, target) = attacks[0];
            var matches = new WatchedSubjectMatches();
            if (alone.DirectPlayer && target is not Player
                || !alone.Subject.Matches(attacker, target, source, controller, ref matches)) return 0;
            var worth = new AttackInstructionWorth(actor, controller, attacker.Controller,
                CreatureAttacksEvent.DefendingPlayerOf(target), null);
            var result = ability.Effect.AttackInstructionValue(worth);
            if (target is not Player player || !AttackRewardPolicy.CanHitPlayerUnblocked(attacker, player)) return result;
            if (ability.Effect is EffectDef.WhereX counted && CountedTurnChangeFamily.Pump(counted.Then) is { } pump
                && counted.BattlefieldAmount(new LiveScope(source, controller, source.ActiveEffects), attacker) is { } amount)
                return result + (pump.Power.XMultiplier ?? 0) * amount;
            return result + (CountedTurnChangeFamily.Pump(ability.Effect)?.Power.Printed ?? 0);
        }

        if (ability.When is not TriggerDef.DeclaredGroup group) return 0;
        var powerChange = CountedTurnChangeFamily.Pump(ability.Effect) is
            { Who: Affected.DeclaredAttackers, Power.Printed: { } power } ? power : 0;
        if (group.Form == TriggerDef.DeclaredGroupForm.EquippedCreatureAndOthers)
            return attacks.Count > group.AtLeast && attacks.Any(attack => attack.Attacker == source.AttachedTo)
                ? ability.Effect.AttackInstructionValue(new(actor, controller, actor, null, null))
                    + (powerChange == 0 ? 0 : attacks.Sum(attack => PowerChange(attack, powerChange))) : 0;

        var value = 0;
        foreach (var (target, count) in targets)
        {
            if (count < group.AtLeast || !group.MatchesSide(actor, target, controller)) continue;
            var groupPowerChange = 0;
            if (group.With is not null || powerChange != 0)
            {
                WatchedSubject? subject = group.With is { } filter ? new(filter, TriggerPlayer.You, false, null) : null;
                var qualifying = 0;
                foreach (var attack in attacks)
                {
                    if (!ReferenceEquals(attack.DefendingPlayerOrPlaneswalker, target)
                        || subject is { } watched && !watched.Matches(attack.Attacker, source, controller, atDeclaration: true))
                        continue;
                    qualifying++;
                    if (powerChange != 0) groupPowerChange += PowerChange(attack, powerChange);
                }
                if (qualifying < group.AtLeast) continue;
            }
            var defender = CreatureAttacksEvent.DefendingPlayerOf(target);
            var named = group.Form == TriggerDef.DeclaredGroupForm.OpponentAttacksYourPlaneswalker ? actor : defender;
            value += ability.Effect.AttackInstructionValue(new(actor, controller, actor, defender, named)) + groupPowerChange;
        }
        return value;
    }

    private static int PowerChange(AttackerDeclaration attack, int change) =>
        attack is { Attacker: var creature, DefendingPlayerOrPlaneswalker: Player defender }
            && AttackRewardPolicy.CanHitPlayerUnblocked(creature, defender)
            ? Math.Max(-creature.CombatDamagePower(), change) : 0;

    internal static CombatPlan Improve(GameContext context, AttackRequest request, CombatPlan plan)
    {
        var actor = context.Self;
        if (actor.Game?.Services.Triggers.HasDeclarationForecast != true) return plan;
        if (WatchedCombatForecast.For(actor) is not { ValuesDeclaration: true } forecast) return plan;
        if (plan.Attackers.Any(attack => attack.DefendingPlayerOrPlaneswalker is not Player)) return plan;
        var best = plan;
        var bestReward = forecast.DeclarationValue(plan.Attackers);
        var bestScore = Score(plan, bestReward);
        var empty = new CombatPlan([]);
        if (bestScore < 0 && request.Check(empty) is null)
        {
            best = empty;
            bestReward = bestScore = 0;
        }
        var defenders = request.Defenders;
        foreach (var attacker in request.Eligible)
        foreach (var defender in request.DefendersFor(attacker, defenders))
        {
            if (defender is not Player player || !AttackRewardPolicy.CanHitPlayerUnblocked(attacker, player)) continue;
            if (!CombatAbilities.HasVigilance(attacker) && actor.Game?.Players.Any(other =>
                other.IsInGame && other != actor && OpponentThreat.CanWinSoon(actor, other)) == true) continue;
            var candidate = new CombatPlan([new(attacker, player)]);
            if (request.CostOf(candidate) is not null || request.Check(candidate) is not null
                || forecast.KeepSafe(candidate).Attackers.Count == 0) continue;
            var reward = forecast.DeclarationValue(candidate.Attackers);
            if (reward <= bestReward && best == plan) continue;
            var score = Score(candidate, reward);
            if (score <= bestScore) continue;
            best = candidate;
            bestReward = reward;
            bestScore = score;
        }
        return best;

        static int Score(CombatPlan choice, int score)
        {
            foreach (var attack in choice.Attackers)
                if (attack.DefendingPlayerOrPlaneswalker is Player defending
                    && AttackRewardPolicy.CanHitPlayerUnblocked(attack.Attacker, defending))
                    score += OpponentThreat.AttackDamage(attack.Attacker);
            return score;
        }
    }
}
