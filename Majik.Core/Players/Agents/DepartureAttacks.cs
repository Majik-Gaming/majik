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
        plan = DelayedCombatValue.KeepHome(you, plan);
        if (plan.Attackers.Count == 0 || you.Game?.Services.Triggers is not { HasWatchedDepartures: true } triggers) return plan;
        var ready = new Dictionary<Player, List<Permanent>>();
        var risked = new List<Permanent>();
        var risks = new Dictionary<Player, int>();
        Dictionary<Permanent, AttackChange>? changes = null;
        if (WatchedCombatForecast.For(you) is { ValuesDeclaration: true } forecast)
            forecast.Declaration(plan.Attackers, out changes);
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
                || !Dies(defender, blockers, attack, changes?.GetValueOrDefault(attack.Attacker) ?? default)) return false;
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

    // Apart from the loop above, whose locals a lambda there would move to the heap for every attack.
    private static bool Dies(Player defender, List<Permanent> blockers, AttackerDeclaration attack, AttackChange change) =>
        blockers.Exists(blocker => Kills(defender, blocker, attack, change));

    private static bool Kills(Player defender, Permanent blocker, AttackerDeclaration attack, AttackChange change)
    {
        var attacker = attack.Attacker;
        if (!BlockLegality.CanBlock(blocker, attacker, null)) return false;
        return CombatExchangeForecast.Play(defender, [attacker], new BlockPlan([new(blocker, attacker)]),
            attack.DefendingPlayerOrPlaneswalker, change).Departures.Contains(attacker);
    }
}
