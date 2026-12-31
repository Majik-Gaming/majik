using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;

namespace Majik.Core.Players.Agents;

/// <summary>Keeps home an attacker whose death in a block would, with the deaths already risked, cost the attacking
/// player the game (CR 508.1, 603.2c, 704.5a–b). Both bots settle their attack through it.</summary>
internal static class DepartureAttacks
{
    internal static CombatPlan KeepHome(Player you, CombatPlan plan)
    {
        if (plan.Attackers.Count == 0 || you.Game?.Services.Triggers is not { HasWatchedDepartures: true } triggers) return plan;
        var ready = new Dictionary<Player, List<Permanent>>();
        var risked = new List<Permanent>();
        var risks = new Dictionary<Player, int>();
        List<AttackerDeclaration>? kept = null;
        for (var i = 0; i < plan.Attackers.Count; i++)
        {
            var attack = plan.Attackers[i];
            if (!Loses(attack)) kept?.Add(attack);
            else if (Wins()) return plan;
            else kept ??= [.. plan.Attackers.Take(i)];
        }
        return kept is null ? plan : plan with { Attackers = kept };

        bool Loses(AttackerDeclaration attack)
        {
            if (CreatureAttacksEvent.DefendingPlayerOf(attack.DefendingPlayerOrPlaneswalker) is not { } defender) return false;
            var blockers = Ready(defender);
            // A creature blocks one attacker, so no more of them die here than there are blockers.
            if (risks.GetValueOrDefault(defender) >= blockers.Count
                || !blockers.Exists(blocker => Kills(blocker, attack.Attacker))) return false;
            risked.Add(attack.Attacker);
            if (triggers.WatchedDeparture(risked, you).LosesGame())
            {
                risked.RemoveAt(risked.Count - 1);
                return true;
            }
            risks[defender] = risks.GetValueOrDefault(defender) + 1;
            return false;
        }

        // CR 510.3a, 704.3: the last opponent has lost before a trigger of the same damage can resolve.
        bool Wins() => plan.Attackers[0].DefendingPlayerOrPlaneswalker is Player last
            && DamageEventCombatRisk.WinsThroughBlocks(you, last, plan.Attackers
                .Where(attack => attack.DefendingPlayerOrPlaneswalker == (object)last).Select(attack => attack.Attacker), Ready(last));

        List<Permanent> Ready(Player defender) => ready.TryGetValue(defender, out var known) ? known
            : ready[defender] = [.. defender.Zones.Battlefield.CardsView.Creatures().Where(creature => !creature.IsTapped)];
    }

    private static bool Kills(Permanent blocker, Permanent attacker)
    {
        if (!BlockLegality.CanBlock(blocker, attacker, null) || !DepartureWatchValue.DiesInCombat(attacker, blocker,
            BlockKeywordForecast.BlockerDamage(blocker, attacker), attacker.GetEffectiveToughness() - attacker.MarkedDamage)) return false;
        // CR 702.7b: a blocker that dies in the first damage step deals nothing in the second.
        return !DepartureWatchValue.StrikesFirst(attacker) || DepartureWatchValue.StrikesFirst(blocker)
            || !DepartureWatchValue.DiesInCombat(blocker, attacker, attacker.CombatDamagePower(),
                BlockKeywordForecast.BlockerToughness(blocker, attacker) - blocker.MarkedDamage);
    }
}
