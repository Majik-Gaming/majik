using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Combat;

/// <summary>Bounded block candidates shared by search, rollout, and attack forecasts.</summary>
internal static class BlockCombatEval
{
    internal const int MaxBlockPlans = 50;

    internal static IReadOnlyList<BlockPlan> ForecastPlans(
        Player defender, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> blockers, int limit = MaxBlockPlans)
    {
        var services = defender.Game?.Services;
        var request = new BlockRequest(defender, attackers, blockers, services?.Effects, services?.AttackRestrictions);
        return EnumeratePlans(attackers, blockers, request, limit: limit);
    }

    public static IReadOnlyList<BlockPlan> EnumeratePlans(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers,
        BlockRequest? request = null, bool includeGreedy = false, IReadOnlyList<Permanent>? lifeAttackers = null,
        int limit = MaxBlockPlans)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var plans = new List<BlockPlan>();
        var capacity = SurvivalBlocks.ExtraCapacity(attackers.Count, eligibleBlockers, request?.Effects);
        var legalDefault = request?.Default ?? BlockPlan.None;
        Add(legalDefault);
        if (attackers.Count == 0 || eligibleBlockers.Count == 0) return plans;

        var greedy = BlockPlan.None;
        if ((includeGreedy || capacity is not null) && (request?.Defender ?? eligibleBlockers[0].Controller) is { } defender)
        {
            greedy = CombatPolicy.GreedyBlocks(defender, attackers, eligibleBlockers, capacity,
                lifeAttackers ?? (capacity is not null ? attackers : null));
            greedy = request?.Repair(greedy) ?? greedy;
            if (capacity is not null)
            {
                Add(greedy);
                // Even at a safe life total, one creature can chump several
                // attackers. Keep that option when the greedy plan preserved it.
                var cover = SurvivalBlocks.Cover(attackers, eligibleBlockers, capacity, lifeAttackers);
                Add(request?.Repair(cover) ?? cover);
            }
        }

        // Reserve the ordinary search's greedy choice at the end. Shared-block
        // choices go first, before singles can use the remaining budget.
        var reserve = capacity is null && greedy.Blockers.Count > 0 && !seen.Contains(PlanKey(greedy)) ? 1 : 0;
        var attempts = plans.Count + reserve;
        if (attempts >= limit) goto done;
        foreach (var attacker in attackers)
        {
            foreach (var blocker in eligibleBlockers)
            {
                if (!BlockLegality.CanBlock(blocker, attacker, request?.Effects)) continue;
                Add(new BlockPlan([new(blocker, attacker)]));
                if (++attempts == limit) goto done;
            }
        }

        foreach (var attacker in attackers)
        {
            if (CombatDeclarationRules.MaxBlockers(attacker, request?.Effects) is < 2) continue;
            for (var i = 0; i < eligibleBlockers.Count; i++)
            {
                var first = eligibleBlockers[i];
                if (!BlockLegality.CanBlock(first, attacker, request?.Effects)) continue;
                for (var j = i + 1; j < eligibleBlockers.Count; j++)
                {
                    var second = eligibleBlockers[j];
                    if (!BlockLegality.CanBlock(second, attacker, request?.Effects)) continue;
                    Add(new BlockPlan([new(first, attacker), new(second, attacker)]));
                    if (++attempts == limit) goto done;
                }
            }
        }

        done:
        if (reserve > 0) Add(greedy);
        return plans;

        void Add(BlockPlan plan)
        {
            if (request?.Check(plan) is null && seen.Add(PlanKey(plan))) plans.Add(plan);
        }
    }

    /// <summary>
    /// Score each candidate plan via <see cref="ScorePlan"/> and return the
    /// plan with the highest score. The score is from the DEFENDER's perspective
    /// (higher = better for the blocker). The lethal-aware check ensures that a
    /// plan that lets the defender die scores <c>double.MinValue</c>, so any
    /// survival block beats taking lethal damage — even a chump block that
    /// sacrifices the blocker.
    /// </summary>
    public static BlockPlan PickBest(
        IReadOnlyList<BlockPlan> candidates,
        IReadOnlyList<Permanent> attackers,
        int defenderLife,
        ArchetypeWeights weights,
        IReadOnlySet<Permanent>? lifeAttackers = null)
    {
        if (candidates.Count == 0)
            return BlockPlan.None;

        // Every plan is scored the same way, or a block of a creature with flanking or rampage would not compare with the rest.
        var damageSteps = attackers.Any(BlockKeywordForecast.CanChangeCombat)
            || candidates.Any(plan => plan.Blockers.Count > 1
                && plan.Blockers.Select(d => d.Blocker).Distinct().Count() < plan.Blockers.Count);
        var best = candidates[0];
        var bestScore = ScorePlan(best, attackers, defenderLife, weights, damageSteps, lifeAttackers);

        for (int i = 1; i < candidates.Count; i++)
        {
            var score = ScorePlan(candidates[i], attackers, defenderLife, weights, damageSteps, lifeAttackers);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidates[i];
            }
        }

        return best;
    }

    /// <summary>
    /// Score a <see cref="BlockPlan"/> from the DEFENDER's perspective.
    ///
    /// <para>
    /// Lethal check: if unblocked attacker power ≥ defender's current life, the
    /// plan is lethal and scores <c>double.MinValue</c>. This ensures any
    /// survival block (including a chump that sacrifices the blocker) beats
    /// taking fatal damage.
    /// </para>
    ///
    /// <para>
    /// Components:
    /// <list type="bullet">
    ///   <item>Life saved (damage prevented by blocks) × LifeDelta weight.</item>
    ///   <item>
    ///     Attacker power killed (attacker killed by blockers) × BoardPower weight
    ///     — positive (defender's board benefit).
    ///   </item>
    ///   <item>
    ///     Blocker power lost (blocker dies to attacker) × BoardPower weight
    ///     — negative (defender's board cost).
    ///   </item>
    /// </list>
    /// </para>
    /// </summary>
    private static double ScorePlan(
        BlockPlan plan,
        IReadOnlyList<Permanent> allAttackers,
        int defenderLife,
        ArchetypeWeights weights,
        bool damageSteps,
        IReadOnlySet<Permanent>? lifeAttackers)
    {
        var (through, attackersLost, blockersLost) = damageSteps
            ? ProjectDamage(plan, allAttackers, lifeAttackers, abilities: weights.Abilities)
            : ProjectSingleBlocks(plan, allAttackers, weights.Abilities);
        if (through >= defenderLife) return double.MinValue;
        var totalAttackPower = (damageSteps && lifeAttackers is not null ? lifeAttackers : allAttackers.AsEnumerable())
            .Sum(a => a.CombatDamagePower());
        var threatScale = Math.Clamp((double)totalAttackPower / defenderLife, 0, 5);
        return weights.LifeDelta * (totalAttackPower - through) * threatScale
             + weights.BoardPower * (attackersLost - blockersLost);
    }

    private static bool HasCombatTriggers(BlockPlan plan)
    {
        for (var i = 0; i < plan.Blockers.Count; i++)
            if (BlockKeywordForecast.CanChangeCombat(plan.Blockers[i].Attacker)) return true;
        return false;
    }

    private static (int Through, double AttackersLost, double BlockersLost) ProjectSingleBlocks(
        BlockPlan plan, IReadOnlyList<Permanent> allAttackers, double abilities)
    {
        // Group blockers by attacker InstanceId for gang-block handling.
        var blockersByAttackerId = plan.Blockers
            .GroupBy(d => d.Attacker.InstanceId)
            .ToDictionary(g => g.Key, g => g.Select(d => d.Blocker).ToList());

        int unblockedDamage = 0;
        double attackersKilledPower = 0; // points of attackers killed
        double blockersKilledPower = 0;  // points of blockers killed

        foreach (var att in allAttackers)
        {
            if (!blockersByAttackerId.TryGetValue(att.InstanceId, out var stackedBlockers)
                || stackedBlockers.Count == 0)
            {
                unblockedDamage += att.CombatDamagePower();
                continue;
            }

            // Sum blocker power to check if attacker dies.
            int totalBlockerPower = stackedBlockers.Sum(b => b.CombatDamagePower());
            bool attackerDies = totalBlockerPower >= att.GetEffectiveToughness();
            if (attackerDies)
                attackersKilledPower += PermanentWorth.CombatLoss(att, abilities);

            // Attacker's power is distributed across blockers (optimal for
            // attacker = maximise kills). Use ascending toughness ordering.
            int remaining = att.CombatDamagePower();
            foreach (var blk in stackedBlockers.OrderBy(b => b.GetEffectiveToughness()))
            {
                if (remaining >= blk.GetEffectiveToughness())
                {
                    blockersKilledPower += PermanentWorth.CombatLoss(blk, abilities);
                    remaining -= blk.GetEffectiveToughness();
                }
            }
        }

        return (unblockedDamage, attackersKilledPower, blockersKilledPower);
    }

    internal sealed record DamageProjection(Func<Permanent, Permanent, int, int> Replace,
        Action<Permanent, int, bool> RecordHit);

    /// <summary>Project both damage steps with one assignment budget per
    /// creature per step (CR 510.1d, 510.2, 510.4). Assign lethal in ascending
    /// order of remaining toughness, combining damage from different sources.</summary>
    internal static (int Through, double AttackersLost, double BlockersLost) ProjectDamage(
        BlockPlan plan, IReadOnlyList<Permanent> attackers, IReadOnlySet<Permanent>? lifeAttackers = null,
        Action<Permanent, int>? recordThrough = null, double abilities = 1, DamageProjection? projection = null,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null)
    {
        var blockersByAttacker = plan.Blockers.ToLookup(d => d.Attacker, d => d.Blocker);
        var attackersByBlocker = plan.Blockers.ToLookup(d => d.Blocker, d => d.Attacker);
        var blockers = attackersByBlocker.Select(g => g.Key).ToArray();
        var remaining = attackers.Concat(blockers).ToDictionary(c => c, c =>
            (boosted is not null && boosted.TryGetValue(c, out var stats) ? stats.Toughness : c.GetEffectiveToughness())
            - c.MarkedDamage);
        var keywordChanges = HasCombatTriggers(plan) ? BlockKeywordChanges(blockersByAttacker) : null;
        if (keywordChanges is not null)
            foreach (var (creature, change) in keywordChanges)
                remaining[creature] = (int)Math.Clamp((long)remaining[creature] + change, int.MinValue, int.MaxValue);
        var through = 0;
        if (remaining.Keys.Any(StrikesFirst)) DamageStep(first: true);
        DamageStep(first: false);
        return (through, Lost(attackers), Lost(blockers));

        double Lost(IEnumerable<Permanent> creatures)
            => creatures.Where(c => remaining[c] <= 0).Sum(c => PermanentWorth.CombatLoss(c, abilities));

        void DamageStep(bool first)
        {
            var dealt = new Dictionary<Permanent, int>();
            var assigned = projection is null ? dealt : new Dictionary<Permanent, int>();
            if (projection is null) AssignBlockers();
            foreach (var attacker in attackers)
                if (DealsDamage(attacker)) Assign(attacker, blockersByAttacker[attacker],
                    spill: !blockersByAttacker.Contains(attacker) || CombatAbilities.HasTrample(attacker));
            if (projection is not null) AssignBlockers();
            foreach (var (creature, amount) in dealt)
                remaining[creature] -= amount;

            void AssignBlockers()
            {
                foreach (var blocker in blockers)
                    if (DealsDamage(blocker)) Assign(blocker, attackersByBlocker[blocker], spill: false);
            }

            bool Alive(Permanent creature) => remaining[creature] > 0
                || projection is not null && CombatAbilities.HasIndestructible(creature)
                && (keywordChanges is null || !keywordChanges.TryGetValue(creature, out var change)
                    || (long)creature.GetEffectiveToughness() + change > 0);

            bool DealsDamage(Permanent creature)
                => Alive(creature) && (first ? StrikesFirst(creature)
                    : !CombatAbilities.HasFirstStrike(creature) || CombatAbilities.HasDoubleStrike(creature));

            void Assign(Permanent source, IEnumerable<Permanent> recipients, bool spill)
            {
                var power = boosted is not null && boosted.TryGetValue(source, out var stats)
                    ? stats.Damage : source.CombatDamagePower();
                if (keywordChanges is not null && keywordChanges.TryGetValue(source, out var change))
                    power = (int)Math.Clamp((long)power + change, 0, int.MaxValue);
                if (power == 0) return;
                var deathtouch = CombatAbilities.HasDeathtouch(source);
                foreach (var recipient in recipients.Where(Alive)
                             .OrderBy(c => remaining[c] - assigned.GetValueOrDefault(c)))
                {
                    var already = assigned.GetValueOrDefault(recipient);
                    var lethal = Math.Max(0, remaining[recipient] - already);
                    var damage = Math.Min(power, deathtouch ? Math.Min(1, lethal) : lethal);
                    assigned[recipient] = already + (deathtouch && damage > 0 ? lethal : damage);
                    if (projection is not null && damage > 0)
                    {
                        var actual = projection.Replace(source, recipient, damage);
                        if (deathtouch && actual > 0 && !CombatAbilities.HasIndestructible(recipient))
                            actual = Math.Max(actual, remaining[recipient]);
                        dealt[recipient] = dealt.GetValueOrDefault(recipient) + actual;
                    }
                    power -= damage;
                    if (power == 0) break;
                }
                if (spill && power > 0 && (lifeAttackers is null || lifeAttackers.Contains(source)))
                {
                    through += power;
                    recordThrough?.Invoke(source, power);
                    projection?.RecordHit(source, power, first);
                }
            }
        }

        static bool StrikesFirst(Permanent c) => CombatAbilities.HasFirstStrike(c) || CombatAbilities.HasDoubleStrike(c);
    }

    private static Dictionary<Permanent, int>? BlockKeywordChanges(ILookup<Permanent, Permanent> blocks)
    {
        Dictionary<Permanent, int>? changes = null;
        foreach (var pair in blocks)
        {
            var attacker = pair.Key;
            if (!BlockKeywordForecast.CanChangeCombat(attacker)) continue;
            var rampage = BlockKeywordForecast.RampageBonus(attacker, pair.Count());
            if (rampage > 0) Change(attacker, rampage);
            foreach (var blocker in pair)
            {
                var flanking = BlockKeywordForecast.FlankingLoss(attacker, blocker);
                if (flanking > 0) Change(blocker, -flanking);
            }
        }
        return changes;

        void Change(Permanent creature, int delta)
        {
            changes ??= new();
            changes[creature] = (int)Math.Clamp((long)changes.GetValueOrDefault(creature) + delta, int.MinValue, int.MaxValue);
        }
    }

    internal static string PlanKey(BlockPlan plan)
    {
        if (plan.Blockers.Count == 0) return "Block:{}";
        if (plan.Blockers.Count == 1)
        {
            var pair = plan.Blockers[0];
            return $"Block:{{{pair.Blocker.InstanceId:N}>{pair.Attacker.InstanceId:N}}}";
        }
        var pairs = plan.Blockers.OrderBy(d => d.Blocker.InstanceId).ThenBy(d => d.Attacker.InstanceId);
        return $"Block:{{{string.Join(",", pairs.Select(d => $"{d.Blocker.InstanceId:N}>{d.Attacker.InstanceId:N}"))}}}";
    }
}
