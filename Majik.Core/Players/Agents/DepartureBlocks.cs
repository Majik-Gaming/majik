using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Reconsider an otherwise legal block plan if its departures and damage together would kill the defender
/// (CR 509.1, 603.2c, 704.5a–b). Both bots keep their ordinary plan if it survives.</summary>
internal static class DepartureBlocks
{
    internal static BlockPlan KeepAlive(GameContext game, BlockRequest request, BlockPlan proposal)
    {
        if (proposal.Blockers.Count == 0 || game.Self.Game?.Services.Triggers is not { HasWatchedDepartures: true } triggers)
            return proposal;
        return Repair(game, request, proposal, triggers);
    }

    private static BlockPlan Repair(GameContext game, BlockRequest request, BlockPlan proposal, TriggerManager triggers)
    {
        if (!Loses(game, request.Attackers, proposal, triggers, requireDepartureRisk: true)) return proposal;
        foreach (var attacker in request.Attackers)
        {
            var freed = proposal.Blockers.Where(block => block.Attacker == attacker).ToArray();
            if (freed.Length == 0) continue;
            var kept = proposal.Blockers.Where(block => block.Attacker != attacker).ToList();
            if (Survives(new(kept))) return new(kept);

            foreach (var other in request.Attackers)
            {
                if (other == attacker || kept.Exists(block => block.Attacker == other)
                    || freed.Any(block => !BlockLegality.CanBlock(block.Blocker, other, request.Effects)
                        || DamageEventCombatRisk.BlockLoses(game.Self, block.Blocker, other)
                        || BlockChangeValue.BlockLoses(game.Self, block.Blocker, other))) continue;
                var moved = new BlockPlan([.. kept, .. freed.Select(block => new BlockerDeclaration(block.Blocker, other))]);
                if (Survives(moved)) return moved;
            }
        }
        return Survives(BlockPlan.None) ? BlockPlan.None : proposal;

        bool Survives(BlockPlan plan) => !Loses(game, request.Attackers, plan, triggers) && request.Check(plan) is null;
    }

    private static bool Loses(GameContext game, IReadOnlyList<Permanent> attackers, BlockPlan plan, TriggerManager triggers,
        bool requireDepartureRisk = false)
    {
        var defender = game.Self;
        var forecast = CombatExchangeForecast.Play(defender, attackers, plan);
        var harm = new OpponentThreat.Harm();
        var hits = new Dictionary<Permanent, int>();
        foreach (var hit in forecast.Hits)
        {
            if (hit.Recipient != defender) continue;
            harm += OpponentThreat.HarmOf(hit.Source, hit.Amount);
            hits[hit.Source] = hits.GetValueOrDefault(hit.Source) + hit.Amount;
        }
        var departure = triggers.WatchedDeparture(forecast.Departures, defender, secondBatchAt: forecast.EarlyDeaths);
        return (!requireDepartureRisk || departure.AddsLethalRisk)
            && (hits.Any(hit => OpponentThreat.CommanderKills(defender, hit.Key, hit.Value))
                || harm.PoisonsOut(defender) || departure.LosesGame(harm.Life));
    }
}
