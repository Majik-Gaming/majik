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
    /// <summary>Another opponent for the whole attack when <paramref name="focus"/> can block the creature with the pump.
    /// A focus this attack can kill, or one whose board can kill the bot, stays the one the attack is weighed against.</summary>
    internal static Player SaferFocus(Player self, AttackRequest request, Player focus, IReadOnlyList<OpponentThreat.Rating> ranked)
    {
        if (ranked.Count < 2) return focus;
        for (var i = 0; i < request.Eligible.Count; i++)
        {
            var attacker = request.Eligible[i];
            if (!HasPump(attacker) || !CanBeBlocked(attacker, focus, request)) continue;
            if (Kills(request.Eligible, focus, bonus: 0) || OpponentThreat.CanWinSoon(self, focus)) return focus;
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

        var pumps = 0;
        for (var i = 0; i < plan.Attackers.Count; i++)
            if (HasPump(plan.Attackers[i].Attacker)) pumps++;
        if (pumps == 0) return plan;

        var self = context.Self;
        var history = game.Services.TurnState;
        var sentTo = AttackersByDefender(plan);
        var result = plan;
        foreach (var opponent in OpponentThreat.Rank(context, self))
        {
            var defender = opponent.Opponent;
            if (sentTo.ContainsKey(defender) || history.HasAttackedThisTurn(self, defender)) continue;

            var current = result.Attackers;
            // X as the declaration stands: a kill it makes is not traded for a bigger X. A loop, not a lambda:
            // its closure would be made for every attack of every game, also without such a creature.
            var attacked = history.OpponentsAttackedThisTurnBy(self);
            foreach (var player in sentTo.Keys)
                if (!history.HasAttackedThisTurn(self, player)) attacked++;
            var bonus = pumps * attacked;
            for (var i = 0; i < current.Count; i++)
            {
                var attack = current[i];
                if (attack.DefendingPlayerOrPlaneswalker is not Player original) continue;
                var sent = sentTo[original];
                if (Kills(sent, original, bonus)
                    || sent.Count == 1 && !history.HasAttackedThisTurn(self, original)
                    || CanBeBlocked(attack.Attacker, defender, request)) continue;

                var redirected = current.ToArray();
                redirected[i] = attack with { DefendingPlayerOrPlaneswalker = defender };
                var candidate = new CombatPlan(redirected);
                if (request.CostOf(candidate) is not null || request.Check(candidate) is not null) continue;
                result = candidate;
                sentTo = AttackersByDefender(result);
                break;
            }
        }
        return result;
    }

    private static Dictionary<Player, List<Permanent>> AttackersByDefender(CombatPlan plan)
    {
        var sentTo = new Dictionary<Player, List<Permanent>>();
        foreach (var attack in plan.Attackers)
        {
            if (attack.DefendingPlayerOrPlaneswalker is not Player defender) continue;
            if (!sentTo.TryGetValue(defender, out var sent)) sentTo[defender] = sent = [];
            sent.Add(attack.Attacker);
        }
        return sentTo;
    }

    /// <summary>Whether the attackers, each with <paramref name="bonus"/> more power, kill the player unblocked: by life,
    /// poison or one commander's damage (CR 704.5a, 704.5c, 704.6c).</summary>
    private static bool Kills(IReadOnlyList<Permanent> attackers, Player defender, int bonus)
    {
        var harm = new OpponentThreat.Harm();
        foreach (var attacker in attackers)
        {
            var strikes = CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1;
            var damage = OpponentThreat.AttackDamage(attacker) + bonus * strikes;
            if (OpponentThreat.CommanderKills(defender, attacker, damage)) return true;
            harm += OpponentThreat.HarmOf(attacker, damage);
        }
        return harm.Kills(defender);
    }

    private static bool CanBeBlocked(Permanent attacker, Player defender, AttackRequest request) =>
        defender.Zones.Battlefield.CardsView.Creatures().Any(blocker =>
            BlockLegality.CanBlock(blocker, attacker, request.Effects));

    private static bool HasPump(Permanent attacker)
    {
        foreach (var ability in attacker.EffectiveAbilities)
            if (ability is TriggeredAbility
                {
                    Definition: { When: TriggerDef.AttacksSelf { While: null }, If: null, Optional: false,
                        Effect: EffectDef.WhereX { Amount: QuantityDef.OpponentsAttackedThisTurn } effect },
                } && CountedAttackPumpRow.PumpOf(effect) is not null)
                return true;
        return false;
    }
}
