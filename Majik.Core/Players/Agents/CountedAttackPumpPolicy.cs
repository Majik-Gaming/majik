using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Improve the declared batch for a group pump that counts the turn's attacked players (CR 508.6).
/// A safe diversion uses the same attackers, so the base policy still decides how many to send or hold back.</summary>
public static class CountedAttackPumpPolicy
{
    internal static Player SaferFocus(AttackRequest request, Player focus, IReadOnlyList<OpponentThreat.Rating> ranked)
    {
        if (ranked.Count < 2) return focus;
        for (var i = 0; i < request.Eligible.Count; i++)
        {
            var attacker = request.Eligible[i];
            if (!HasPump(attacker) || !CanBeBlocked(attacker, focus, request)) continue;
            var legal = request.DefendersFor(attacker);
            foreach (var rating in ranked)
            {
                var defender = rating.Opponent;
                if (defender != focus && legal.Contains(defender) && !CanBeBlocked(attacker, defender, request))
                    return defender;
            }
        }
        return focus;
    }

    public static CombatPlan Improve(GameContext context, CombatPlan plan)
    {
        if (plan.Attackers.Count == 0 || context.AttackDeclaration is not { } request
            || request.Players.Count < 3 || context.Self.Game is not { } game) return plan;

        var fires = false;
        for (var i = 0; i < plan.Attackers.Count; i++)
        {
            if (HasPump(plan.Attackers[i].Attacker))
            {
                fires = true;
                break;
            }
        }
        if (!fires) return plan;

        var self = context.Self;
        var history = game.Services.TurnState;
        var pressure = PressureByDefender(plan);
        var result = plan;
        foreach (var opponent in OpponentThreat.Rank(context, self))
        {
            var defender = opponent.Opponent;
            if (pressure.ContainsKey(defender) || history.HasAttackedThisTurn(self, defender)) continue;

            var current = result.Attackers;
            for (var i = 0; i < current.Count; i++)
            {
                var attack = current[i];
                if (attack.DefendingPlayerOrPlaneswalker is not Player original) continue;
                var sent = pressure[original];
                if (sent.Harm.Kills(original)
                    || sent.Attackers == 1 && !history.HasAttackedThisTurn(self, original)
                    || CanBeBlocked(attack.Attacker, defender, request)) continue;

                var redirected = current.ToArray();
                redirected[i] = attack with { DefendingPlayerOrPlaneswalker = defender };
                var candidate = new CombatPlan(redirected);
                if (request.CostOf(candidate) is not null || request.Check(candidate) is not null) continue;
                result = candidate;
                pressure = PressureByDefender(result);
                break;
            }
        }
        return result;
    }

    private static Dictionary<Player, (int Attackers, OpponentThreat.Harm Harm)> PressureByDefender(CombatPlan plan)
    {
        var pressure = new Dictionary<Player, (int Attackers, OpponentThreat.Harm Harm)>();
        foreach (var attack in plan.Attackers)
        {
            if (attack.DefendingPlayerOrPlaneswalker is not Player defender) continue;
            var sent = pressure.GetValueOrDefault(defender);
            var harm = OpponentThreat.HarmOf(attack.Attacker, OpponentThreat.AttackDamage(attack.Attacker));
            pressure[defender] = (sent.Attackers + 1, sent.Harm + harm);
        }
        return pressure;
    }

    private static bool CanBeBlocked(Permanent attacker, Player defender, AttackRequest request) =>
        defender.Zones.Battlefield.CardsView.Creatures().Any(blocker =>
            BlockLegality.CanBlock(blocker, attacker, request.Effects));

    private static bool HasPump(Permanent attacker)
    {
        foreach (var ability in attacker.EffectiveAbilities)
            if (ability is TriggeredAbility
                {
                    Definition: { When: TriggerDef.AttacksSelf { While: null }, If: null, Optional: false, Effect: var effect },
                } && CountedAttackPumpRow.PumpOf(effect) is not null)
                return true;
        return false;
    }
}
