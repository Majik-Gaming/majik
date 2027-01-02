using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;

namespace Majik.Core.Players.Agents;

/// <summary>Keeps home an attacker whose combat would, with the deaths already risked, cost the attacking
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
        List<CombatExchangeForecast.Hit>? hits = triggers.HasDamageDepartures ? [] : null;
        List<BlockerDeclaration>? blocks = triggers.HasDamageDepartures ? [] : null;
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
            var change = changes?.GetValueOrDefault(attack.Attacker) ?? default;
            if (hits is not null && blocks is not null)
                return DamageLoses(you, defender, attack, change, blockers, risked, hits, blocks);
            // A creature blocks one attacker, so no more of them die here than there are blockers.
            if (risks.GetValueOrDefault(defender) >= blockers.Count
                || !Dies(defender, blockers, attack, change)) return false;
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

    // CR 510.2, 603.4. Killing a blocker can also force the attacker’s controller to draw.
    // Keep the riskiest exchange for each attack, using each blocker once, as in the ordinary death estimate.
    private static bool DamageLoses(Player you, Player defender, AttackerDeclaration attack, AttackChange change,
        List<Permanent> blockers, List<Permanent> risked, List<CombatExchangeForecast.Hit> hits, List<BlockerDeclaration> blocks)
    {
        var triggers = you.Game!.Services.Triggers;
        var attacker = attack.Attacker;
        CombatExchangeForecast.Outcome? worst = null;
        BlockerDeclaration? chosen = null;
        var draws = 0;
        foreach (var blocker in blockers)
        {
            if (!BlockLegality.CanBlock(blocker, attacker, null)) continue;
            var taken = false;
            foreach (var previous in blocks)
                if (previous.Blocker == blocker) { taken = true; break; }
            if (taken) continue;
            var block = new BlockerDeclaration(blocker, attacker);
            var combat = CombatExchangeForecast.Play(defender, [attacker], new BlockPlan([block]),
                attack.DefendingPlayerOrPlaneswalker, change);
            if (combat.Departures.Count == 0) continue;
            blocks.Add(block);
            hits.AddRange(combat.Hits);
            risked.AddRange(combat.Departures);
            var value = triggers.WatchedDeparture(risked, you, exchange: new(hits, blocks));
            risked.RemoveRange(risked.Count - combat.Departures.Count, combat.Departures.Count);
            hits.RemoveRange(hits.Count - combat.Hits.Count, combat.Hits.Count);
            blocks.RemoveAt(blocks.Count - 1);
            if (value.LosesGame()) return true;
            if (value.RequiredDraws <= draws && (worst is not null || !combat.Departures.Contains(attacker))) continue;
            draws = value.RequiredDraws;
            worst = combat;
            chosen = block;
        }
        if (worst is not null)
        {
            risked.AddRange(worst.Departures);
            hits.AddRange(worst.Hits);
            blocks.Add(chosen!);
        }
        return false;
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
