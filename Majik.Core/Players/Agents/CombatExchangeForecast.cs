using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Players.Agents;

/// <summary>Projects the default damage assignment after public block size changes and applies each damage replacement
/// to its assigned packet once (CR 509.3, 510.1–510.4, 615.7).</summary>
internal static class CombatExchangeForecast
{
    internal readonly record struct Hit(Permanent Source, object Recipient, int Amount, bool FirstStrike);
    internal sealed record Outcome(List<Hit> Hits, List<Permanent> Departures, int EarlyDeaths, int BlockLifeCost)
    {
        internal OpponentThreat.Harm HarmTo(Player player)
        {
            var harm = default(OpponentThreat.Harm);
            foreach (var hit in Hits)
                if (hit.Recipient == player) harm += OpponentThreat.HarmOf(hit.Source, hit.Amount);
            return harm;
        }

        internal bool Kills(Player player) => HarmTo(player).Kills(player) || KillsAsCommander(player);

        /// <summary>CR 704.6c: each commander's combat damage counts on its own.</summary>
        internal bool KillsAsCommander(Player player)
        {
            if (player.Game?.Commanders is not { } commanders) return false;
            Dictionary<Permanent, int>? dealt = null;
            foreach (var hit in Hits)
                if (hit.Recipient == player && commanders.IsCommander(hit.Source))
                    (dealt ??= [])[hit.Source] = dealt.GetValueOrDefault(hit.Source) + hit.Amount;
            return dealt?.Any(hit => OpponentThreat.CommanderKills(player, hit.Key, hit.Value)) == true;
        }
    }

    internal static Outcome Play(Player defender, IReadOnlyList<Permanent> attackers, BlockPlan plan, object? defending = null,
        AttackChange attackChange = default, bool priceBlocks = false, Permanent? changedCreature = null)
    {
        var blocks = plan.Blockers.ToLookup(block => block.Attacker, block => block.Blocker);
        var blockedBy = plan.Blockers.ToLookup(block => block.Blocker, block => block.Attacker);
        var dead = new HashSet<Permanent>();
        var watchesDamage = defender.Game?.Services.Triggers.HasWatchedDamage == true;
        var watchesHits = CombatHitValue.CanMatter(defender);
        var arrival = StandingDamageForecast.Preview(defender, card => card is Permanent permanent && dead.Contains(permanent),
            includeBlockTriggers: watchesDamage || watchesHits || priceBlocks
                || plan.Blockers.Count > 0 && BlockKeywordForecast.HasPrintedChanges(plan.Blockers[0].Attacker),
            includeSpendable: watchesDamage || watchesHits);
        Dictionary<Permanent, int>? lostLoyalty = null;
        var redirecting = defender.Replacements?.HasDamageRedirection() == true;
        var price = priceBlocks && !redirecting ? BlockChangeValue.LifeCostOf(defender, plan.Blockers, attackers, arrival) : 0;
        var changes = redirecting
            ? BlockKeywordForecast.ForPlanWithRedirection(defender, attackers, plan, arrival, out price, (_, target, amount) => MarkNoncreature(target, amount))
            : BlockKeywordForecast.ForPlan(plan.Blockers, arrival);
        var combatants = new Dictionary<Permanent, (int Power, int Toughness)>();
        HashSet<Permanent>? regenerated = null;
        var departures = new List<Permanent>();
        var damage = new Dictionary<Permanent, (int Amount, int Counters, bool Deathtouch)>();
        var assigned = new Dictionary<Permanent, int>();
        var hits = new List<Hit>();
        foreach (var attacker in attackers) Add(attacker);
        foreach (var group in blockedBy) Add(group.Key);
        if (changes is not null)
            foreach (var (creature, change) in changes)
                if ((change.Marked != 0 || change.Counters != 0 || change.Deathtouch) && !combatants.ContainsKey(creature))
                    Add(creature);
        RecordDeaths();
        if (attackChange.DoubleStrike || combatants.Keys.Any(creature => FirstStrike(creature) || CombatAbilities.HasDoubleStrike(creature)))
        {
            AssignStep(first: true);
            RecordDeaths();
        }
        var earlyDeaths = departures.Count;
        AssignStep(first: false);
        RecordDeaths();
        if (DelayedCombatValue.Departures(defender, attackers, plan) is { } delayed)
            foreach (var leaving in delayed)
                if (dead.Add(leaving)) departures.Add(leaving);
        return new(hits, departures, earlyDeaths, priceBlocks ? price : 0);

        void Add(Permanent creature)
        {
            var attack = DeclarationChange(creature);
            var change = (changes?.GetValueOrDefault(creature) ?? default) + new BlockKeywordForecast.Size(attack.Power, attack.Toughness);
            var size = change with { Counters = 0 };
            combatants.Add(creature, (size.CombatDamage(creature), creature.GetEffectiveToughness() + change.Toughness));
            if (change.Marked != 0 || change.Counters != 0 || change.Deathtouch)
                damage[creature] = (change.Marked, change.Counters, change.Deathtouch);
        }

        void AssignStep(bool first)
        {
            assigned.Clear();
            var firstHit = hits.Count;
            foreach (var attacker in attackers)
            {
                if (!Deals(attacker)) continue;
                var state = CombatStatus.Of(attacker);
                var attacked = state?.IsAttacking(attacker) == true ? state.DefenderOf(attacker) : defending ?? defender;
                if (attacked is Permanent permanent && dead.Contains(permanent)) attacked = null;
                var wasBlocked = blocks.Contains(attacker) || state?.IsBlocked(attacker) == true;
                var spill = !wasBlocked || DeclarationChange(attacker).Trample || changes?.GetValueOrDefault(attacker).Trample == true
                    || CombatAbilities.HasTrample(attacker) ? attacked : null;
                Assign(attacker, blocks[attacker], spill, first, attacking: true, wasBlocked);
            }
            foreach (var group in blockedBy)
                if (Deals(group.Key)) Assign(group.Key, group, null, first, attacking: false);

            // CR 510.2: damage is simultaneous. Counters cannot shrink a source before
            // it assigns its own damage in this step.
            for (var i = firstHit; i < hits.Count; i++) Mark(hits[i]);

            bool Deals(Permanent creature)
            {
                var attack = DeclarationChange(creature);
                return InCombat(creature) && (attack.DoubleStrike || CombatAbilities.HasDoubleStrike(creature)
                    || FirstStrike(creature) == first);
            }
        }

        void Assign(Permanent source, IEnumerable<Permanent> targets, object? spill, bool first, bool attacking, bool wasBlocked = false)
        {
            var left = Math.Max(0, combatants[source].Power - damage.GetValueOrDefault(source).Counters);
            if (left == 0) return;
            var touch = CombatAbilities.HasDeathtouch(source);
            var targetsInOrder = targets.Where(InCombat).ToArray();
            for (var i = 0; i < targetsInOrder.Length && left > 0; i++)
            {
                var target = targetsInOrder[i];
                var prior = damage.GetValueOrDefault(target);
                var lethal = Math.Max(0, combatants[target].Toughness - target.MarkedDamage - prior.Amount - prior.Counters);
                var earlier = assigned.GetValueOrDefault(target);
                var needed = Math.Max(0, lethal - earlier);
                if (touch && needed > 0) needed = 1;
                var amount = spill is null && i == targetsInOrder.Length - 1 ? left : Math.Min(needed, left);
                if (amount == 0) continue;
                assigned[target] = touch ? lethal : earlier + amount;
                Receive(source, target, amount, attacking ? source : target, attacking ? target : source, first);
                left -= amount;
            }
            if (left > 0 && spill is not null)
                Receive(source, spill, left, source, null, first, wasBlocked);
        }

        void Receive(Permanent source, object recipient, int amount, Permanent attacker, Permanent? blocker, bool first, bool? wasBlocked = null)
        {
            var hit = arrival?.Invoke(source, recipient, amount, attacker, blocker, wasBlocked, first ? 1 : 2)
                ?? (recipient, StandingDamageForecast.Combat(attacker, blocker, recipient, amount));
            if (hit is { Target: { } target, Amount: > 0 }) hits.Add(new(source, target, hit.Amount, first));
        }

        void Mark(Hit hit)
        {
            if (hit.Recipient is not Permanent target) return;
            MarkNoncreature(target, hit.Amount);
            if (!target.IsEffectivelyCreature()) return;
            if (!combatants.ContainsKey(target)) Add(target);
            var prior = damage.GetValueOrDefault(target);
            var counters = CombatAbilities.HasInfect(hit.Source) || CombatAbilities.HasKeyword(hit.Source, "Wither");
            damage[target] = (prior.Amount + (counters ? 0 : hit.Amount), prior.Counters + (counters ? hit.Amount : 0),
                prior.Deathtouch || CombatAbilities.HasDeathtouch(hit.Source));
        }

        void MarkNoncreature(object recipient, int amount)
        {
            if (recipient is not Permanent target || !target.IsEffectivePlaneswalker()) return;
            lostLoyalty ??= [];
            lostLoyalty[target] = lostLoyalty.GetValueOrDefault(target) + amount;
        }

        AttackChange DeclarationChange(Permanent creature) =>
            attackChange != default && (changedCreature is not null ? changedCreature == creature
                : attackers.Count == 1 && attackers[0] == creature) ? attackChange : default;

        bool FirstStrike(Permanent creature) => DeclarationChange(creature).FirstStrike
            || changes?.GetValueOrDefault(creature).FirstStrike == true || CombatAbilities.HasFirstStrike(creature);

        bool InCombat(Permanent creature) => !dead.Contains(creature) && regenerated?.Contains(creature) != true;

        void RecordDeaths()
        {
            foreach (var (creature, stats) in combatants)
            {
                if (!InCombat(creature)) continue;
                var marked = damage.GetValueOrDefault(creature);
                var toughness = stats.Toughness - marked.Counters;
                if (toughness > 0)
                {
                    if (DeclarationChange(creature).Indestructible || CombatAbilities.HasIndestructible(creature)
                        || (!marked.Deathtouch && creature.MarkedDamage + marked.Amount < toughness)) continue;
                    // CR 701.19a: regeneration keeps the permanent and its effects on the battlefield.
                    if (creature.HasRegenerationShield)
                    {
                        (regenerated ??= []).Add(creature);
                        continue;
                    }
                }
                dead.Add(creature);
                departures.Add(creature);
            }
            if (lostLoyalty is null) return;
            // CR 704.5i, 506.4c: a planeswalker with no loyalty leaves before the next strike.
            foreach (var (walker, loss) in lostLoyalty)
                if (walker.GetEffectiveLoyalty() <= loss && dead.Add(walker)) departures.Add(walker);
        }
    }
}
