using Majik.Core.Players.Agents.BotPolicies;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Combat;

/// <summary>Bounded block candidates shared by search, rollout, and attack forecasts.</summary>
internal static class BlockCombatEval
{
    internal const int MaxBlockPlans = 50;

    internal static IReadOnlyList<BlockPlan> ForecastPlans(
        Player defender, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> blockers, int limit = MaxBlockPlans,
        StaticCombatPolicy.Projection? combat = null)
    {
        var services = defender.Game?.Services;
        var request = new BlockRequest(defender, attackers, blockers, services?.Effects, services?.AttackRestrictions);
        return EnumeratePlans(attackers, blockers, request, limit: limit, combat: combat);
    }

    public static IReadOnlyList<BlockPlan> EnumeratePlans(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers,
        BlockRequest? request = null, bool includeGreedy = false, IReadOnlyList<Permanent>? lifeAttackers = null,
        int limit = MaxBlockPlans, StaticCombatPolicy.Projection? combat = null)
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
                if (!CanBlock(blocker, attacker)) continue;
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
                if (!CanBlock(first, attacker)) continue;
                for (var j = i + 1; j < eligibleBlockers.Count; j++)
                {
                    var second = eligibleBlockers[j];
                    if (!CanBlock(second, attacker)) continue;
                    Add(new BlockPlan([new(first, attacker), new(second, attacker)]));
                    if (++attempts == limit) goto done;
                }
            }
        }

        done:
        if (reserve > 0) Add(greedy);
        return plans;

        bool CanBlock(Permanent blocker, Permanent attacker) =>
            combat?.CanBlock(blocker, attacker, request?.Effects) ?? BlockLegality.CanBlock(blocker, attacker, request?.Effects);

        void Add(BlockPlan plan)
        {
            if (combat is not null && plan.Blockers.Any(block => !CanBlock(block.Blocker, block.Attacker))) return;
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
        IReadOnlySet<Permanent>? lifeAttackers = null, Player? defender = null)
    {
        if (candidates.Count == 0)
            return BlockPlan.None;

        // Every plan is scored the same way, or a block of a creature with flanking or rampage would not compare with the rest.
        var damageSteps = BlockKeywordForecast.CanChangeCombat(attackers)
            || StandingDamageForecast.Active(attackers.FirstOrDefault()?.Controller)
            || candidates.Any(plan => plan.Blockers.Count > 1
                && plan.Blockers.Select(d => d.Blocker).Distinct().Count() < plan.Blockers.Count);
        var statics = attackers.FirstOrDefault()?.Controller is { } active ? StaticCombatPolicy.For(active) : null;
        var hitWatchers = defender is not null && CombatHitValue.CanMatter(defender);
        var best = candidates[0];
        var bestScore = ScorePlan(best, attackers, defenderLife, weights, damageSteps, lifeAttackers, statics, defender, hitWatchers);

        for (int i = 1; i < candidates.Count; i++)
        {
            var score = ScorePlan(candidates[i], attackers, defenderLife, weights, damageSteps, lifeAttackers, statics, defender, hitWatchers);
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
        IReadOnlySet<Permanent>? lifeAttackers,
        StaticCombatPolicy? statics, Player? defender, bool hitWatchers)
    {
        var watched = allAttackers.FirstOrDefault()?.Controller?.Game?.Services.Triggers.HasWatchedDamage == true;
        var combat = statics?.After(allAttackers, plan);
        var ring = allAttackers.Count > 0 && allAttackers[0].Controller?.Ring is { TemptCount: >= 3 };
        var delayed = defender?.Game?.Services.Triggers.HasDelayedCombatForecast == true;
        var projects = damageSteps || combat is not null || watched || hitWatchers || ring || delayed;
        var (hitPoints, poison, own) = (0, 0, 0);
        var (through, attackersLost, blockersLost) = hitWatchers && defender is not null
            ? CombatSearch.WatchedBlockCost(defender, allAttackers, plan, out hitPoints, out poison, out own,
                lifeAttackers, combat, abilities: weights.Abilities)
            : projects
                ? ProjectDamage(plan, allAttackers, lifeAttackers, abilities: weights.Abilities, combat: combat, defendingPlayer: defender,
                    includeRingLoss: true)
                : ProjectSingleBlocks(plan, allAttackers, weights.Abilities);
        if (through >= defenderLife) return double.MinValue;
        var totalAttackPower = (projects && lifeAttackers is not null ? lifeAttackers : allAttackers.AsEnumerable())
            .Sum(a => a.CombatDamagePower());
        // Toxic and infect give their counters with the same hits (CR 702.90b, 702.164c).
        if (defender is not null && poison > 0 && defender.PoisonCounters + poison + own >= Player.LethalPoisonCounters)
            return double.MinValue;
        var threatScale = Math.Clamp((double)totalAttackPower / defenderLife, 0, 5);
        return weights.LifeDelta * (totalAttackPower - through) * threatScale
             + weights.BoardPower * (attackersLost - blockersLost)
             - hitPoints / (double)CreatureSacrificeActivationPolicy.PointsPerCard;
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

    internal sealed record DamageProjection(Func<Permanent, Permanent, int, bool, int> Replace,
        Action<Permanent, int, bool> RecordHit);

    /// <summary>Project both damage steps with one assignment budget per
    /// creature per step (CR 510.1d, 510.2, 510.4). Assign lethal in ascending
    /// order of remaining toughness, combining damage from different sources.</summary>
    internal static (int Through, double AttackersLost, double BlockersLost) ProjectDamage(
        BlockPlan plan, IReadOnlyList<Permanent> attackers, IReadOnlySet<Permanent>? lifeAttackers = null,
        Action<Permanent, int>? recordThrough = null, double abilities = 1, DamageProjection? projection = null,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null,
        StaticCombatPolicy.Projection? combat = null, Player? defendingPlayer = null,
        Action<Permanent, object, int>? recordDamage = null,
        Action<WatchedDamageValue.Cost>? recordWatchedCost = null, bool includeSpendable = false, bool includeRingLoss = false)
    {
        var blockersByAttacker = plan.Blockers.ToLookup(d => d.Attacker, d => d.Blocker);
        HashSet<Permanent>? departed = null;
        var active = attackers.FirstOrDefault()?.Controller;
        var watched = active?.Game?.Services.Triggers.HasWatchedDamage == true;
        var ring = includeRingLoss && active?.Ring is { TemptCount: >= 4, RingBearer: not null };
        var blockTriggers = plan.Blockers.Count > 0 && BlockKeywordForecast.HasPrintedChanges(plan.Blockers[0].Attacker);
        // A caller that records each hit prices what arrives: a doubled hit counts there as well.
        var everyReplacement = blockTriggers || recordDamage is not null;
        var standing = projection is null && (StandingDamageForecast.Active(active) || everyReplacement || watched || includeSpendable)
            ? StandingDamageForecast.Preview(active, card => card is Permanent p && departed?.Contains(p) == true,
                includeBlockTriggers: everyReplacement || watched, includeSpendable: watched || includeSpendable) : null;
        var forecastsDealt = projection is not null || standing is not null;
        var attackersByBlocker = plan.Blockers.ToLookup(d => d.Blocker, d => d.Attacker);
        var blockers = attackersByBlocker.Select(g => g.Key).ToArray();
        var remaining = attackers.Concat(blockers).ToDictionary(c => c, c =>
            (boosted is not null && boosted.TryGetValue(c, out var stats) ? stats.Toughness : c.GetEffectiveToughness() + (combat?.SizeDelta(c).Toughness ?? 0))
            - c.MarkedDamage);
        var defenderForTriggers = defendingPlayer ?? (plan.Blockers.Count > 0 ? plan.Blockers[0].Blocker.Controller : null);
        var blockChanges = defenderForTriggers?.Replacements?.HasDamageRedirection() == true
            ? BlockKeywordForecast.ForPlanWithRedirection(defenderForTriggers, attackers, plan, standing, out _)
            : BlockKeywordForecast.ForPlan(plan.Blockers, standing);
        if (blockChanges is not null)
            foreach (var (creature, change) in blockChanges)
            {
                if (!remaining.TryGetValue(creature, out var toughness))
                {
                    if (change.Marked == 0 && change.Counters == 0 && !change.Deathtouch) continue;
                    toughness = creature.GetEffectiveToughness() + (combat?.SizeDelta(creature).Toughness ?? 0) - creature.MarkedDamage;
                }
                remaining[creature] = (int)Math.Clamp((long)toughness + change.Toughness - change.Counters - change.Marked,
                    int.MinValue, int.MaxValue);
                if (change.Deathtouch && !Has(creature, "Indestructible"))
                    remaining[creature] = Math.Min(0, remaining[creature]);
            }
        var through = 0;
        var lifeLostToRing = 0;
        var initialCombat = combat;
        HashSet<Permanent>? destroyedByTrigger = null;
        StaticPlayerPolicy.DamageFacts? earlyPlayerDamage = null;
        HashSet<Permanent>? firstStrikers = null;
        var hasEarlyStep = false;
        if (blockChanges is not null)
            foreach (var creature in remaining.Keys)
                if (IsLethal(creature)) (departed ??= []).Add(creature);
        foreach (var creature in remaining.Keys)
        {
            if (!StrikesEarly(creature)) continue;
            hasEarlyStep = true;
            if (combat is null) break;
            (firstStrikers ??= []).Add(creature);
        }
        if (hasEarlyStep)
        {
            earlyPlayerDamage = combat?.TrackPlayerDamage();
            DamageStep(first: true);
            if (combat is not null || standing is not null || destroyedByTrigger is not null) AfterEarlyDamage();
        }
        DamageStep(first: false);
        if (DelayedCombatValue.Departures(active, attackers, plan) is { } delayed)
            (departed ??= []).UnionWith(delayed);
        through += lifeLostToRing;
        return remaining.Count == attackers.Count + blockers.Length ? (through, Lost(attackers), Lost(blockers))
            : (through, Lost(attackers) + Lost(RedirectedLosses(activeSide: true)),
                Lost(blockers) + Lost(RedirectedLosses(activeSide: false)));

        IEnumerable<Permanent> RedirectedLosses(bool activeSide) => remaining.Keys.Where(creature =>
            (creature.Controller == active) == activeSide && !attackers.Contains(creature) && !attackersByBlocker.Contains(creature));

        // Include destruction known to the watcher forecast. Other triggered changes, such as counters,
        // choices and damage outside its modeled deaths, resolve in the game (CR 510.4, 603.3).
        void AfterEarlyDamage()
        {
            if (combat is not null) Update(combat.AfterDamage(earlyPlayerDamage));
            // Finish state-based actions before evaluating characteristics for the regular step (CR 704.3, 510.4).
            while (true)
            {
                var previousLosses = departed?.Count ?? 0;
                foreach (var creature in remaining.Keys)
                    if (IsLethal(creature)) (departed ??= []).Add(creature);
                if (combat is null || departed is null || departed.Count == previousLosses) return;
                Update(combat.Without(departed));
            }

            void Update(StaticCombatPolicy.Projection next)
            {
                if (ReferenceEquals(next, combat)) return;
                foreach (var creature in remaining.Keys)
                    if (departed?.Contains(creature) != true)
                        remaining[creature] += next.SizeDelta(creature).Toughness - combat!.SizeDelta(creature).Toughness;
                combat = next;
            }
        }

        bool IsLethal(Permanent creature) => destroyedByTrigger?.Contains(creature) == true || remaining[creature] <= 0
            && (combat is null && !forecastsDealt && blockChanges is null
                || !Has(creature, "Indestructible") || ProjectedToughness(creature) <= 0);

        int ProjectedToughness(Permanent creature) =>
            boosted is not null && boosted.TryGetValue(creature, out var stats)
                ? stats.Toughness + (combat?.SizeDelta(creature).Toughness ?? 0) - (initialCombat?.SizeDelta(creature).Toughness ?? 0) + KeywordChange(creature)
                : creature.GetEffectiveToughness() + (combat?.SizeDelta(creature).Toughness ?? 0) + KeywordChange(creature);

        int KeywordChange(Permanent creature) => blockChanges?.GetValueOrDefault(creature) is { } change
            ? change.Toughness - change.Counters : 0;

        double Lost(IEnumerable<Permanent> creatures)
            => creatures.Where(c => departed?.Contains(c) == true || IsLethal(c)
                    || active?.Ring is { TemptCount: >= 3, RingBearer: { } bearer }
                    && attackersByBlocker[c].Contains(bearer) && RingChoices.SpendsBlocker(bearer, c))
                .Sum(c => PermanentWorth.CombatLoss(c, abilities));

        void DamageStep(bool first)
        {
            var dealt = new Dictionary<Permanent, int>();
            HashSet<Permanent>? toDestroy = null;
            var assigned = forecastsDealt ? new Dictionary<Permanent, int>() : dealt;
            if (!forecastsDealt) AssignBlockers();
            foreach (var attacker in attackers)
                if (DealsDamage(attacker)) Assign(attacker, blockersByAttacker[attacker],
                    spill: !blockersByAttacker.Contains(attacker) || Tramples(attacker));
            if (forecastsDealt) AssignBlockers();
            foreach (var (creature, amount) in dealt)
                remaining[creature] -= amount;
            if (toDestroy is not null) (destroyedByTrigger ??= []).UnionWith(toDestroy);

            void AssignBlockers()
            {
                foreach (var blocker in blockers)
                    if (DealsDamage(blocker)) Assign(blocker, attackersByBlocker[blocker], spill: false);
            }

            bool Alive(Permanent creature) => departed?.Contains(creature) != true && !IsLethal(creature);

            bool DealsDamage(Permanent creature)
                => Alive(creature) && (Has(creature, "Double strike")
                    || (combat is null ? Has(creature, "First strike") : firstStrikers?.Contains(creature) == true) == first);

            void RecordArrival(Permanent dealer, (object? Target, int Amount) hit)
            {
                if (hit is not { Target: { } recipient, Amount: > 0 and var amount }) return;
                recordDamage?.Invoke(dealer, recipient, amount);
                if (!watched || active is null) return;
                var cost = WatchedDamageValue.AfterDamage(active, dealer, recipient, amount);
                if (cost.DestroysDealer && !Has(dealer, "Indestructible")) (toDestroy ??= []).Add(dealer);
                if (cost.DestroysRecipient && recipient is Permanent permanent && !Has(permanent, "Indestructible"))
                    (toDestroy ??= []).Add(permanent);
                recordWatchedCost?.Invoke(cost);
            }

            void Assign(Permanent source, IEnumerable<Permanent> recipients, bool spill)
            {
                var power = Damage(source);
                if (blockChanges is not null && blockChanges.TryGetValue(source, out var change))
                    power = (int)Math.Clamp((long)power + change.DamageOf(source), 0, int.MaxValue);
                if (power == 0) return;
                var deathtouch = Has(source, "Deathtouch");
                var fights = false;
                var ordered = recipients.Where(Alive).OrderBy(c => remaining[c] - assigned.GetValueOrDefault(c));
                var unassignedRecipients = (standing is not null || recordDamage is not null) && !spill ? ordered.Count() : 0;
                foreach (var recipient in ordered)
                {
                    fights = true;
                    var already = assigned.GetValueOrDefault(recipient);
                    var lethal = Math.Max(0, remaining[recipient] - already);
                    var damage = Math.Min(power, deathtouch ? Math.Min(1, lethal) : lethal);
                    // A creature without trample assigns any excess to the last creature (CR 510.1c–d).
                    if (--unassignedRecipients == 0) damage = power;
                    assigned[recipient] = already + (deathtouch && damage > 0 ? lethal : damage);
                    (object? Target, int Amount) hit = (recipient, damage);
                    if (forecastsDealt && damage > 0)
                    {
                        hit = projection is not null ? (recipient, projection.Replace(source, recipient, damage, first))
                            : blockersByAttacker.Contains(source)
                                ? standing!(source, recipient, damage, source, recipient, strikeStep: first ? 1 : 2)
                            : standing!(source, recipient, damage, recipient, source, strikeStep: first ? 1 : 2);
                        RecordCreature(hit);
                        if (hit is { Target: Player player, Amount: > 0 } && player == defenderForTriggers)
                        {
                            through += hit.Amount;
                            recordThrough?.Invoke(source, hit.Amount);
                        }
                    }
                    if (ring && hit.Target is Player ringHit && ringHit == defenderForTriggers)
                        lifeLostToRing += RingChoices.HitLifeLoss(source, ringHit, hit.Amount);
                    if (watched || recordDamage is not null) RecordArrival(source, hit);
                    if (first && earlyPlayerDamage is not null)
                        earlyPlayerDamage.Add(source.Controller, hit.Target as Player, hit.Amount, Has(source, "Lifelink"),
                            Has(source, "Infect"), toxic: CombatAbilities.GetToxic(source));
                    power -= damage;
                    if (power == 0) break;
                }
                if (spill && power > 0 && (lifeAttackers is null || lifeAttackers.Contains(source)))
                {
                    if (standing is not null || ring || watched || recordDamage is not null || first && earlyPlayerDamage is not null)
                    {
                        var combatState = CombatStatus.Of(source);
                        var defender = combatState?.IsAttacking(source) == true ? combatState.DefenderOf(source) : defendingPlayer;
                        var hit = standing is not null && defender is not null
                            ? standing(source, defender, power, source, null,
                                blockersByAttacker.Contains(source) || combatState?.IsBlocked(source) == true, first ? 1 : 2) : (defender, power);
                        if (standing is not null) RecordCreature(hit);
                        if (ring && hit.Item1 is Player ringHit && ringHit == defenderForTriggers)
                            lifeLostToRing += RingChoices.HitLifeLoss(source, ringHit, hit.Item2);
                        if (watched || recordDamage is not null) RecordArrival(source, hit);
                        if (first) earlyPlayerDamage?.Add(source.Controller, hit.Item1 as Player, hit.Item2, Has(source, "Lifelink"),
                            Has(source, "Infect"), toxic: CombatAbilities.GetToxic(source));
                        power = hit.Item1 == defender ? hit.Item2 : 0;
                    }
                    through += power;
                    recordThrough?.Invoke(source, power);
                    projection?.RecordHit(source, power, first);
                }
                // More than lethal damage to a creature, or damage to a planeswalker, still gains the life (CR 120.3f, 510.1c).
                else if (first && power > 0 && (spill || fights))
                    earlyPlayerDamage?.Add(source.Controller, null, power, Has(source, "Lifelink"), infect: false);

                void RecordCreature((object? Target, int Amount) hit)
                {
                    if (hit is not { Target: Permanent recipient, Amount: > 0 } || !recipient.IsEffectivelyCreature()) return;
                    if (!remaining.ContainsKey(recipient))
                        remaining.Add(recipient, ProjectedToughness(recipient) - recipient.MarkedDamage);
                    var loss = deathtouch && !Has(recipient, "Indestructible") ? Math.Max(hit.Amount, remaining[recipient]) : hit.Amount;
                    dealt[recipient] = dealt.GetValueOrDefault(recipient) + loss;
                }
            }
        }

        int Damage(Permanent source)
        {
            if (boosted is null || !boosted.TryGetValue(source, out var stats))
                return combat?.Damage(source) ?? source.CombatDamagePower();
            return combat is not null && !ReferenceEquals(combat, initialCombat)
                ? Math.Max(0, stats.Damage + combat.Damage(source) - initialCombat!.Damage(source)) : stats.Damage;
        }

        bool StrikesEarly(Permanent creature) => Has(creature, "First strike") || Has(creature, "Double strike");
        bool Tramples(Permanent creature) => Has(creature, "Trample") || Has(creature, "Trample over planeswalkers");
        bool Has(Permanent creature, string keyword) =>
            (keyword == "First strike" && blockChanges?.GetValueOrDefault(creature).FirstStrike == true
                || keyword == "Trample" && blockChanges?.GetValueOrDefault(creature).Trample == true)
            || (combat?.Has(creature, keyword) ?? CombatAbilities.HasKeyword(creature, keyword));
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
