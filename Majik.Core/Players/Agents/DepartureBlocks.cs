using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Reconsider an otherwise legal block plan if its departures and damage together would kill the defender
/// (CR 509.1, 603.2c, 704.5a–b). Both bots keep their ordinary plan if it survives.</summary>
internal static class DepartureBlocks
{
    // Creatures looked at over all plans of the last search: every plan of four against four, a hundred of forty against forty.
    private const int SearchWork = 8_000;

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
                    || freed.Any(block => !Allowed(block.Blocker, other))) continue;
                var moved = new BlockPlan([.. kept, .. freed.Select(block => new BlockerDeclaration(block.Blocker, other))]);
                if (Survives(moved)) return moved;
            }
        }
        return Survives(BlockPlan.None) ? BlockPlan.None : Search() ?? proposal;

        // Every other plan with one attacker a creature, as far as the work goes. Choice 0 keeps what was proposed for the
        // creature, so the plans nearest the proposal come first.
        BlockPlan? Search()
        {
            var choices = request.Eligible.Select(ChoicesOf).Where(options => options.Count > 1).ToArray();
            var picked = new int[choices.Length];
            for (var work = SearchWork; work > 0; work -= request.Attackers.Count + request.Eligible.Count)
            {
                var place = 0;
                while (place < picked.Length && ++picked[place] == choices[place].Count) picked[place++] = 0;
                if (place == picked.Length) return null;
                var plan = new BlockPlan([.. picked.SelectMany((choice, index) => choices[index][choice])]);
                if (Survives(plan)) return plan;
            }
            return null;
        }

        List<BlockerDeclaration[]> ChoicesOf(Permanent blocker)
        {
            BlockerDeclaration[] proposed = [.. proposal.Blockers.Where(block => block.Blocker == blocker)];
            List<BlockerDeclaration[]> options = [proposed];
            if (proposed.Length > 0) options.Add([]);
            foreach (var attacker in request.Attackers)
                if (!(proposed.Length == 1 && proposed[0].Attacker == attacker)
                    && Allowed(blocker, attacker))
                    options.Add([new(blocker, attacker)]);
            return options;
        }

        bool Allowed(Permanent blocker, Permanent attacker) =>
            BlockLegality.CanBlock(blocker, attacker, request.Effects)
            && !DamageEventCombatRisk.BlockLoses(game.Self, blocker, attacker)
            && !BlockChangeValue.BlockLoses(game.Self, blocker, attacker);

        bool Survives(BlockPlan plan) => !Loses(game, request.Attackers, plan, triggers) && request.Check(plan) is null;
    }

    private static bool Loses(GameContext game, IReadOnlyList<Permanent> attackers, BlockPlan plan, TriggerManager triggers,
        bool requireDepartureRisk = false)
    {
        var defender = game.Self;
        var forecast = CombatExchangeForecast.Play(defender, attackers, plan,
            priceBlocks: defender.Game?.Services.Triggers.HasBlockChangeListeners == true);
        if (OpponentThreat.TakesTheLastLife(defender, forecast.BlockLifeCost)) return true;
        var harm = new OpponentThreat.Harm();
        var hits = new Dictionary<Permanent, int>();
        foreach (var hit in forecast.Hits)
        {
            if (hit.Recipient != defender) continue;
            harm += OpponentThreat.HarmOf(hit.Source, hit.Amount);
            hits[hit.Source] = hits.GetValueOrDefault(hit.Source) + hit.Amount;
        }
        var departure = triggers.WatchedDeparture(forecast.Departures, defender, forecast.EarlyDeaths,
            new(forecast.Hits, plan.Blockers));
        return (!requireDepartureRisk || departure.AddsLethalRisk)
            && (hits.Any(hit => OpponentThreat.CommanderKills(defender, hit.Key, hit.Value))
                || harm.PoisonsOut(defender) || departure.LosesGame(harm.Life + forecast.BlockLifeCost));
    }
}
