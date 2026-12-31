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
                        || DamageEventCombatRisk.BlockLoses(game.Self, block.Blocker, other))) continue;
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
        var blocks = plan.Blockers.ToLookup(block => block.Attacker, block => block.Blocker);
        var blockedBy = plan.Blockers.ToLookup(block => block.Blocker, block => block.Attacker);
        var combatants = new Dictionary<Permanent, (int Power, int Toughness)>();
        foreach (var attacker in attackers)
        {
            var bonus = BlockKeywordForecast.RampageBonus(attacker, blocks[attacker].Count());
            combatants[attacker] = (attacker.CombatDamagePower() + bonus, attacker.GetEffectiveToughness() + bonus);
        }
        foreach (var group in blockedBy)
        {
            var blocker = group.Key;
            var flanking = group.Sum(attacker => BlockKeywordForecast.FlankingLoss(attacker, blocker));
            combatants[blocker] = (Math.Max(0, blocker.CombatDamagePower() - flanking), blocker.GetEffectiveToughness() - flanking);
        }
        var dead = new HashSet<Permanent>();
        var departures = new List<Permanent>();
        var damage = new Dictionary<Permanent, (int Amount, bool Deathtouch)>();
        var hits = new Dictionary<Permanent, int>();
        var harm = new OpponentThreat.Harm();
        RecordDeaths();
        if (combatants.Keys.Any(DepartureWatchValue.StrikesFirst))
        {
            AssignStep(first: true);
            RecordDeaths();
            foreach (var creature in damage.Keys)
                damage[creature] = (damage[creature].Amount, false);
        }
        var earlyDeaths = departures.Count;
        AssignStep(first: false);
        RecordDeaths();
        var departure = triggers.WatchedDeparture(departures, game.Self, secondBatchAt: earlyDeaths);
        return (!requireDepartureRisk || departure.AddsLethalRisk)
            && (hits.Any(hit => OpponentThreat.CommanderKills(game.Self, hit.Key, hit.Value))
                || harm.PoisonsOut(game.Self) || departure.LosesGame(harm.Life));

        void AssignStep(bool first)
        {
            foreach (var attacker in attackers)
            {
                if (!Deals(attacker)) continue;
                var blockers = blocks[attacker];
                var through = Assign(attacker, blockers);
                if (through == 0 || game.Combat?.DefenderOf(attacker) is Permanent
                    || blocks.Contains(attacker) && !CombatAbilities.HasTrample(attacker)) continue;
                harm += OpponentThreat.HarmOf(attacker, through);
                hits[attacker] = hits.GetValueOrDefault(attacker) + through;
            }
            foreach (var group in blockedBy)
                if (Deals(group.Key)) Assign(group.Key, group);

            bool Deals(Permanent creature) => !dead.Contains(creature)
                && (CombatAbilities.HasDoubleStrike(creature) || CombatAbilities.HasFirstStrike(creature) == first);
        }

        // As in the bot's combat valuation, divide damage to get the most lethal assignments.
        int Assign(Permanent source, IEnumerable<Permanent> targets)
        {
            var left = combatants[source].Power;
            if (left == 0) return 0;
            var touch = CombatAbilities.HasDeathtouch(source);
            foreach (var target in targets.Where(target => !dead.Contains(target)).OrderBy(Needed))
            {
                var assigned = Math.Min(left, Needed(target));
                if (touch) assigned = Math.Min(assigned, 1);
                var already = damage.GetValueOrDefault(target);
                damage[target] = (already.Amount + assigned, already.Deathtouch || touch && assigned > 0);
                left -= assigned;
                if (left == 0) break;
            }
            return left;
        }

        int Needed(Permanent target)
        {
            var marked = damage.GetValueOrDefault(target);
            return marked.Deathtouch ? 0 : Math.Max(0, combatants[target].Toughness - target.MarkedDamage - marked.Amount);
        }

        void RecordDeaths()
        {
            foreach (var (creature, stats) in combatants)
            {
                var marked = damage.GetValueOrDefault(creature);
                if ((stats.Toughness <= 0
                    || Dies(creature, creature.MarkedDamage + marked.Amount, marked.Deathtouch, stats.Toughness))
                    && dead.Add(creature)) departures.Add(creature);
            }
        }
    }

    private static bool Dies(Permanent creature, int damage, bool touch, int toughness) =>
        (damage >= toughness || touch) && !CombatAbilities.HasIndestructible(creature) && !creature.HasRegenerationShield;
}
