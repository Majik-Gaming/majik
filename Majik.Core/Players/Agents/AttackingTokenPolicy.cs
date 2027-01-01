using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>The visible entrant and damage already aimed in its simultaneous batch (CR 508.4).</summary>
public sealed record AttackEntryHint(Permanent Entrant, IReadOnlyDictionary<object, int> PendingDamage);

/// <summary>Both bots value the same token reward for declaring attackers and use the same combat-entry choice.</summary>
public static class AttackingTokenPolicy
{
    public static IReadOnlyList<object>? ChooseDefender(GameContext context, ChoiceRequest request)
    {
        if (request.AttackEntry is not { } hint || CombatStatus.Of(context.Self) is not { } combat) return null;

        var attacker = hint.Entrant;
        var damage = OpponentThreat.AttackDamage(attacker);
        var chosen = request.Candidates.MaxBy(target =>
        {
            var defender = CreatureAttacksEvent.DefendingPlayerOf(target)!;
            var blockers = combat.BlockersDeclared ? 0 : Blocking(defender, attacker);
            var open = blockers < CombatDeclarationRules.MinBlockers(attacker);
            var through = hint.PendingDamage.GetValueOrDefault(target);
            if (open)
                foreach (var creature in combat.AttackingCreatures())
                    if (Equals(combat.DefenderOf(creature), target) && !combat.IsBlocked(creature)
                        && (combat.BlockersDeclared || Blocking(defender, creature) < CombatDeclarationRules.MinBlockers(creature)))
                        through += OpponentThreat.AttackDamage(creature);

            var life = target switch
            {
                Player player => player.LifeTotal,
                Permanent { IsBattle: true } battle => battle.Counters.Count(Counters.CounterType.Defense),
                Permanent walker => walker.GetEffectiveLoyalty() ?? int.MaxValue,
                _ => int.MaxValue,
            };
            var finishes = open && through < life && damage >= life - through;
            return (Eliminates: target is Player && finishes, Open: open,
                Finishes: finishes, Fresh: through < life, Player: target is Player, Blockers: -blockers,
                Threat: OpponentThreat.Score(context.Self, defender));
        });
        return chosen is null ? [] : [chosen];
    }

    /// <summary>Find a safe declaration that adds to the historical token count. Keep prior targets that already give
    /// a new opponent or a kill. A forecast does not build the tokens or change attack history.</summary>
    public static CombatPlan Improve(GameContext context, CombatPlan plan)
    {
        if (context.AttackDeclaration is not { } request || context.Self.Game is not { } game
            || context.ActivePlayer != context.Self
            || context.CurrentPhase != StepStateType.DeclareAttackers && !context.CombatStillAhead) return plan;
        plan = DeclaredGroupValue.Improve(context, request, plan);
        var reward = RewardOf(game.Services.Triggers.CombatForecastTriggers, context.Self);
        if (reward.Batches == 0) return plan;

        var history = game.Services.TurnState;
        var self = context.Self;
        var already = history.OpponentsAttackedThisTurnBy(self);
        var best = plan;
        foreach (var defender in request.Defenders.OfType<Player>())
        {
            if (history.HasAttackedThisTurn(self, defender)
                || best.Attackers.Any(attack => ReferenceEquals(attack.DefendingPlayerOrPlaneswalker, defender))) continue;

            if (best.Attackers.Count == 0)
                best = StartAttack(context, request, defender, reward, already + 1) ?? best;
            else
                best = DivertAttack(request, best, defender, self, history) ?? best;
        }

        // Declaring at a previously attacked player can still earn the tokens from that earlier combat.
        if (best.Attackers.Count == 0 && already > 0)
            foreach (var defender in request.Defenders.OfType<Player>())
                if (StartAttack(context, request, defender, reward, already) is { } attack) return attack;
        return best;
    }

    // The base policy sent nobody. It may be keeping a blocker home, and the tokens enter tapped, so they can't
    // take its place on the opponents' turns (CR 110.5b, 509.1a).
    private static CombatPlan? StartAttack(GameContext context, AttackRequest request, Player defender,
        (int Batches, int Power) reward, int opponentsAttacked)
    {
        var self = context.Self;
        bool? othersCanKill = null, defenderCanKill = null;
        foreach (var attacker in request.Eligible)
        {
            if (!request.DefendersFor(attacker).Contains(defender)) continue;
            // Discount the largest possible hit for each available blocker in a conservative lethal estimate.
            var blockers = defender.Zones.Battlefield.CardsView.Count(card => card is Permanent creature
                && creature.IsEffectivelyCreature() && !creature.IsTapped && !CombatAbilities.HasCantBlock(creature));
            var harm = OpponentThreat.AttackDamage(attacker);
            var tokens = (long)reward.Batches * opponentsAttacked;
            var kills = TakesTheLastLife(defender,
                harm + tokens * reward.Power - (long)blockers * Math.Max(harm, reward.Power));
            if (!kills && Blocking(defender, attacker) >= CombatDeclarationRules.MinBlockers(attacker)) continue;
            if (!CombatAbilities.HasVigilance(attacker)
                && ((othersCanKill ??= OpponentThreat.Others(context, self)
                        .Any(other => other != defender && OpponentThreat.CanWinSoon(self, other)))
                    || !kills && (defenderCanKill ??= OpponentThreat.CanWinSoon(self, defender)))) continue;
            var candidate = new CombatPlan([new(attacker, defender)]);
            if (request.CostOf(candidate) is null && request.Check(candidate) is null) return candidate;
        }
        return null;
    }

    private static CombatPlan? DivertAttack(AttackRequest request, CombatPlan plan, Player defender, Player self,
        TurnState history)
    {
        var direct = new Dictionary<Player, (int Count, long Damage)>();
        foreach (var attack in plan.Attackers)
        {
            if (attack.DefendingPlayerOrPlaneswalker is not Player player) continue;
            var aim = direct.GetValueOrDefault(player);
            direct[player] = (aim.Count + 1, aim.Damage + OpponentThreat.AttackDamage(attack.Attacker));
        }

        for (var i = 0; i < plan.Attackers.Count; i++)
        {
            var attack = plan.Attackers[i];
            if (attack.DefendingPlayerOrPlaneswalker is not Player original) continue;
            var aim = direct[original];
            if (aim.Count == 1 && !history.HasAttackedThisTurn(self, original)
                || TakesTheLastLife(original, aim.Damage)
                || !request.DefendersFor(attack.Attacker).Contains(defender)
                || Blocking(defender, attack.Attacker) >= CombatDeclarationRules.MinBlockers(attack.Attacker)) continue;
            var diverted = plan.Attackers.ToArray();
            diverted[i] = attack with { DefendingPlayerOrPlaneswalker = defender };
            var candidate = new CombatPlan(diverted);
            return request.CostOf(candidate) is null && request.Check(candidate) is null ? candidate : null;
        }
        return null;
    }

    private static bool TakesTheLastLife(Player defender, long damage) =>
        new OpponentThreat.Harm((int)Math.Clamp(damage, 0, int.MaxValue), 0).TakesTheLastLife(defender);

    private static int Blocking(Player defender, Permanent attacker) =>
        defender.Zones.Battlefield.CardsView.Count(card => card is Permanent blocker
            && BlockLegality.CanBlock(blocker, attacker, effects: null));

    private static (int Batches, int Power) RewardOf(IReadOnlyList<TriggeredAbility> triggers, Player player)
    {
        var batches = 0;
        var smallest = int.MaxValue;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger.Definition is
                {
                    When: TriggerDef.PlayerAttacks { While: null, With: null, AtLeast: 1, ByAnyPlayer: false, ByOpponent: false,
                        AgainstEnchantedPlayer: false },
                    Effect: EffectDef.CreateCreatureTokens
                        { Count: QuantityDef.OpponentsAttackedThisTurn, TappedAndAttacking: true } batch,
                    If: null,
                }
                && trigger.Source is Permanent { IsPresentOnBattlefield: true } source
                && ReferenceEquals(source.Controller, player) && trigger.IsActiveFace())
            {
                batches++;
                smallest = Math.Min(smallest, batch.Power);
            }
        }
        return (batches, smallest);
    }
}
