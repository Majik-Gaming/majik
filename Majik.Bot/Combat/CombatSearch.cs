using Majik.Core.Players.Agents.BotPolicies;
using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using BlockerDeclaration = Majik.Core.Players.Agents.BlockerDeclaration;
using Majik.Core.Zones;

namespace Majik.Bot.Combat;

/// <summary>
/// Depth-limited minimax over attacker subsets, bounded by work, not time:
/// the same game state gives the same plan on any machine and under any load
/// (the same seed plays the same game at any gate shard count; #3849).
///
/// Two passes (iterative deepening):
///   Pass 1 — for each attacker subset, project opponent blocks greedily
///   (cheap, used for every board size). Always runs to completion: it is
///   bounded by 2^TopKAttackers subsets, and cutting it short on the clock
///   made the answer depend on machine load (a busy runner could stop
///   before scoring any attack and so never attack; issue 3602).
///   Pass 2 — if the board is small enough that exhaustive opponent block
///   assignment is tractable AND its exact work (the block assignments it
///   scores, counted before it starts) fits the work budget, redo the search
///   with true minimax over opponent block assignments (pessimistic for bot).
///   This catches cases where the greedy block projection is over-optimistic
///   for the attacker, leading to a false-positive attack. Otherwise the
///   pass-1 plan stands.
/// </summary>
internal static class CombatSearch
{
    private const int TopKAttackers = 8;

    // Pass 2 is exponential in (attackers x blockers). Cap both sides at 4
    // so worst case is 2^4 subsets x 5^4 assignments = 10,000 evaluations.
    private const int DeepAttackerCap = 4;
    private const int DeepBlockerCap = 4;

    /// <summary>Block assignments pass 2 may score. The largest pass 2 the
    /// caps allow (4 attackers, 4 blockers) scores 2,200, so by default it
    /// always runs.</summary>
    public const int DefaultWorkBudget = 10_000;

    public static (CombatPlan plan, double score) FindBestAttackPlan(
        GameContext ctx, Player self, IReadOnlyList<Permanent> eligible,
        ArchetypeWeights weights, int workBudget,
        IBotDecisionSink? sink = null) =>
        // Nobody left to attack: no attack.
        LegalAttacks.Focus(ctx, self) is { } focus
            ? FindBestAttackPlan(self, focus, eligible, weights, workBudget, sink)
            : (CombatPlan.None, 0);

    /// <summary>The best attack on <paramref name="opp"/> alone, and its score
    /// (zero for not attacking). <paramref name="accompanied"/>: other creatures
    /// already attack someone else, so no attacker here is alone (CR 506.5).</summary>
    public static (CombatPlan plan, double score) FindBestAttackPlan(
        Player self, Player opp, IReadOnlyList<Permanent> eligible,
        ArchetypeWeights weights, int workBudget,
        IBotDecisionSink? sink = null, bool accompanied = false) =>
        FindBestAttackPlan(self, opp, eligible, weights, workBudget, out _, sink, accompanied,
            watched: AttackRewardPolicy.WatchDeclaration(self));

    internal static (CombatPlan plan, double score) FindBestAttackPlan(
        Player self, Player opp, IReadOnlyList<Permanent> eligible,
        ArchetypeWeights weights, int workBudget, out double triggerReward,
        IBotDecisionSink? sink = null, bool accompanied = false, IReadOnlySet<ICard>? committedReturns = null,
        WatchedCombatForecast? watched = null, int? lifeRemaining = null)
    {
        sink ??= NullBotDecisionSink.Instance;
        var pump = AttackerPumpForecast.For(self);
        Dictionary<Permanent, IReadOnlyList<(ICard Card, int Value)>>? returns = null;
        for (var i = 0; i < eligible.Count; i++)
        {
            var attacker = eligible[i];
            var offers = GraveyardReturnPolicy.AttackOffers(attacker);
            if (offers.Count > 0 && (committedReturns is null || offers.Any(offer => !committedReturns.Contains(offer.Card))))
                (returns ??= []).Add(attacker, offers);
        }
        var usable = pump is null ? eligible.Where(c => c.CombatDamagePower() > 0).ToList() : eligible.ToList();
        if (pump is null && watched is not null)
            usable.AddRange(eligible.Where(c => c.CombatDamagePower() <= 0 && watched.ForAttack(c, opp).RewardsAttack));
        if (returns is not null && pump is null)
            foreach (var creature in returns.Keys)
                if (creature.CombatDamagePower() <= 0 && watched?.ForAttack(creature, opp).RewardsAttack != true)
                    usable.Add(creature);
        if (watched is not null)
            usable.RemoveAll(attacker => watched.ForAttack(attacker, opp).Removes(attacker));
        if (usable.Count > TopKAttackers)
            usable = returns is null ? usable.OrderByDescending(c => c.CombatDamagePower()).Take(TopKAttackers).ToList()
                : TopRewardingAttackers(usable, returns, committedReturns, weights.BoardPower / 2d);

        // CR 509.1b — tapped creatures can't block (attacker-independent part
        // of BlockLegality.CanBlock); per-pair restrictions (flying,
        // protection) are checked via the memo below.
        var oppBlockers = opp.Zones.Battlefield.GetCards().Creatures()
            .Where(c => !c.IsTapped).ToList();
        Dictionary<Permanent, double>? openHitRewards = null;
        foreach (var attacker in usable)
        {
            var worth = AttackRewardPolicy.OnOpenHit(attacker, opp);
            if (worth != 0) (openHitRewards ??= []).Add(attacker, worth);
        }
        var groupedHits = GroupedHitAttackValue.For(self)?.Against(opp, usable);
        var speedHits = Majik.Core.Players.Agents.BotPolicies.SpeedChoices.CanAdvance(self)
            ? usable.Where(attacker => AttackRewardPolicy.CanHitPlayerUnblocked(attacker, opp)).ToHashSet() : null;

        var memo = new BlockLegalityMemo();
        var sharedBlocks = SurvivalBlocks.ExtraCapacity(usable.Count, oppBlockers) is not null;
        // Spread the forecast's work over the attacker subsets; each forecast
        // keeps space for the default and both greedy plans.
        var forecastLimit = Math.Clamp(workBudget / (1 << usable.Count), 3, BlockCombatEval.MaxBlockPlans);
        // Track all scored subsets so we can surface alternatives. List is
        // bounded by 2^TopKAttackers = 256 in the worst case — cheap.
        var scored = new List<(IReadOnlyList<Permanent> subset, double score, bool deep)>();

        // Pass 1: greedy block projection over all attacker subsets.
        var (best, bestScore) = SearchSubsets(
            usable, oppBlockers, opp, weights,
            WithAttackRewards((subset, blockers) =>
            {
                StaticCombatPolicy.Projection? combat = null;
                var stats = pump?.Project(subset, out combat);
                memo.Project(combat);
                var score = sharedBlocks
                    ? ScoreSharedBlockForecast(opp, subset, blockers, weights, forecastLimit, stats, combat)
                    : ScoreSubsetGreedy(subset, blockers, weights, opp, memo, stats);
                return score + LootWorth(subset);
            },
                openHitRewards, groupedHits, returns, committedReturns, weights.BoardPower / 2d, speedHits,
                watched, opp, lifeRemaining ?? self.LifeTotal),
            scored, deep: false, accompanied);

        bool usedDeep = false;
        // Pass 2 (iterative deepening): if the board is small and its work
        // fits the budget, redo with true opponent-block enumeration. This is
        // strictly more accurate; replace best plan only when the deeper
        // score disagrees.
        if (!sharedBlocks && usable.Count <= DeepAttackerCap
            && oppBlockers.Count <= DeepBlockerCap
            && DeepPassWork(usable.Count, oppBlockers.Count) <= workBudget)
        {
            var deepScored = new List<(IReadOnlyList<Permanent> subset, double score, bool deep)>();
            (best, bestScore) = SearchSubsets(
                usable, oppBlockers, opp, weights,
                WithAttackRewards((subset, blockers) =>
                {
                    StaticCombatPolicy.Projection? combat = null;
                    var stats = pump?.Project(subset, out combat);
                    memo.Project(combat);
                    return ScoreSubsetMinimax(subset, blockers, weights, opp, memo, stats) + LootWorth(subset);
                },
                    openHitRewards, groupedHits, returns, committedReturns, weights.BoardPower / 2d, speedHits,
                    watched, opp, lifeRemaining ?? self.LifeTotal),
                deepScored, deep: true, accompanied);
            scored.Clear();
            scored.AddRange(deepScored);
            usedDeep = true;
        }

        triggerReward = 0;
        if (groupedHits is not null || openHitRewards is not null || watched is not null)
        {
            var sent = best.Attackers.Select(attack => attack.Attacker).ToArray();
            triggerReward = (groupedHits?.Score(sent) ?? 0) + OpenHitReward(openHitRewards, sent, opp, oppBlockers)
                + (watched is null ? 0 : sent.Sum(attacker => watched.ForAttack(attacker, opp).DefenderPressure));
        }
        EmitDecision(self, opp, best, bestScore, scored, oppBlockers, usedDeep, sink);
        return (best, bestScore);

        int LootWorth(IReadOnlyList<Permanent> subset) => self.Ring is { TemptCount: >= 2, RingBearer: { } bearer }
            && subset.Contains(bearer) ? RingChoices.DrawReward(bearer) : 0;
    }

    internal static (int Through, double AttackersLost, double BlockersLost) WatchedBlockCost(
        Player defender, IReadOnlyList<Permanent> attackers, BlockPlan blocks,
        out int points, out int poison, out int ownPoison, IReadOnlySet<Permanent>? lifeAttackers = null,
        StaticCombatPolicy.Projection? combat = null, double abilities = 1,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null)
    {
        var hitPoints = 0;
        var hitPoison = 0;
        var damagePoison = 0;
        var projected = BlockCombatEval.ProjectDamage(blocks, attackers, lifeAttackers, abilities: abilities,
            boosted: boosted, combat: combat, defendingPlayer: defender, recordDamage: Arrived, includeSpendable: true, includeRingLoss: true);
        points = hitPoints;
        poison = hitPoison;
        ownPoison = damagePoison;
        return projected;

        void Arrived(Permanent attacker, object recipient, int damage)
        {
            if (recipient != defender) return;
            var cost = CombatHitBlockValue.For(defender, attacker, damage);
            hitPoints += cost.Points;
            hitPoison += cost.Poison;
            damagePoison += OpponentThreat.HarmOf(attacker, damage, singleHit: true).Poison;
        }
    }

    private static List<Permanent> TopRewardingAttackers(List<Permanent> usable,
        Dictionary<Permanent, IReadOnlyList<(ICard Card, int Value)>> returns, IReadOnlySet<ICard>? committed,
        double returnWeight) => usable.OrderByDescending(attacker =>
            attacker.CombatDamagePower() + (returns.TryGetValue(attacker, out var offers)
                ? offers.Where(offer => committed?.Contains(offer.Card) != true).Max(offer => offer.Value) * returnWeight
                : 0)).Take(TopKAttackers).ToList();

    private static Func<IReadOnlyList<Permanent>, IReadOnlyList<Permanent>, double> WithAttackRewards(
        Func<IReadOnlyList<Permanent>, IReadOnlyList<Permanent>, double> score, Dictionary<Permanent, double>? openHits,
        GroupedHitAttackValue.Forecast? grouped, Dictionary<Permanent, IReadOnlyList<(ICard Card, int Value)>>? returns,
        IReadOnlySet<ICard>? committed, double returnWeight, IReadOnlySet<Permanent>? speedHits,
        WatchedCombatForecast? watched, Player defender, int life)
    {
        return openHits is null && grouped is null && returns is null && speedHits is not { Count: > 0 } && watched is null ? score
            : AddRewards(score, openHits, grouped, returns, committed, returnWeight, speedHits, watched, defender, life);

        static Func<IReadOnlyList<Permanent>, IReadOnlyList<Permanent>, double> AddRewards(
            Func<IReadOnlyList<Permanent>, IReadOnlyList<Permanent>, double> score, Dictionary<Permanent, double>? openHits,
            GroupedHitAttackValue.Forecast? grouped, Dictionary<Permanent, IReadOnlyList<(ICard Card, int Value)>>? returns,
            IReadOnlySet<ICard>? committed, double returnWeight, IReadOnlySet<Permanent>? speedHits,
            WatchedCombatForecast? watched, Player defender, int life)
        {
            HashSet<ICard>? reserved = null;
            return (attackers, blockers) =>
            {
                var loss = 0;
                var pressure = 0;
                var instructionValue = 0;
                if (watched is not null)
                    foreach (var attacker in attackers)
                    {
                        var value = watched.ForAttack(attacker, defender);
                        loss += value.LifeCost;
                        pressure += value.DefenderPressure;
                        instructionValue += value.InstructionValue;
                    }
                if (loss > 0 && loss >= life) return double.MinValue;
                var worth = score(attackers, blockers) + (grouped?.Score(attackers) ?? 0) + pressure - loss + instructionValue;
                if (pressure > 0 && pressure >= defender.LifeTotal) worth += 100;
                worth += OpenHitReward(openHits, attackers, defender, blockers);
                var canAdvanceSpeed = speedHits is { Count: > 0 };
                reserved?.Clear();
                if (returns is not null && committed is not null)
                    (reserved ??= new HashSet<ICard>(ReferenceEqualityComparer.Instance)).UnionWith(committed);
                for (var i = 0; i < attackers.Count; i++)
                {
                    var attacker = attackers[i];
                    if (canAdvanceSpeed && speedHits!.Contains(attacker))
                    {
                        worth += Majik.Core.Players.Agents.BotPolicies.SpeedChoices.AdvanceValue;
                        canAdvanceSpeed = false;
                    }
                    if (returns?.TryGetValue(attacker, out var offers) == true)
                        worth += GraveyardReturnPolicy.ReserveBest(offers, ref reserved) * returnWeight;
                }
                return worth;
            };
        }
    }

    // CR 510.3a: a trigger that would lose the game never resolves when the damage beats the last opponent.
    private static double OpenHitReward(Dictionary<Permanent, double>? openHits, IReadOnlyList<Permanent> attackers,
        Player defender, IReadOnlyList<Permanent> blockers)
    {
        if (openHits is null) return 0;
        var worth = 0d;
        bool? wins = null;
        foreach (var attacker in attackers)
        {
            var reward = openHits.GetValueOrDefault(attacker);
            if (reward <= -SacrificeGain.Win / 2 && attacker.Controller is { } self
                && (wins ??= DamageEventCombatRisk.WinsThroughBlocks(self, defender, attackers, blockers))) continue;
            worth += reward;
        }
        return worth;
    }

    /// <summary>CR 506.5 — it can't attack alone.</summary>
    internal static bool NeedsCompany(Permanent attacker) =>
        CombatDeclarationRules.HasMarker(attacker, CombatDeclarationRules.CantAttackAloneKeyword);

    private static double ScoreSharedBlockForecast(
        Player defender, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> blockers,
        ArchetypeWeights weights, int limit, IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted,
        StaticCombatPolicy.Projection? combat)
    {
        var worst = double.PositiveInfinity;
        foreach (var plan in BlockCombatEval.ForecastPlans(defender, attackers, blockers, limit, combat))
        {
            var (through, attackersLost, blockersLost) = BlockCombatEval.ProjectDamage(plan, attackers,
                abilities: weights.Abilities, boosted: boosted, combat: combat?.WithBlocks(plan), defendingPlayer: defender);
            worst = Math.Min(worst, CombatEval.Score(0, through, attackersLost, blockersLost, weights, defender.LifeTotal));
        }
        return worst;
    }

    /// <summary>The block assignments pass 2 scores: for each attacker subset
    /// of size k, every blocker chooses no block or one of the k attackers.</summary>
    internal static long DeepPassWork(int attackers, int blockers)
    {
        long total = 0;
        long subsets = 1; // C(attackers, k)
        for (var k = 0; k <= attackers; k++)
        {
            long perSubset = 1;
            for (var i = 0; i < blockers; i++) perSubset *= k + 1;
            total += subsets * perSubset;
            subsets = subsets * (attackers - k) / (k + 1);
        }
        return total;
    }

    /// <summary>Scores every attacker subset.</summary>
    private static (CombatPlan plan, double score) SearchSubsets(
        IReadOnlyList<Permanent> usable,
        IReadOnlyList<Permanent> oppBlockers,
        Player opp,
        ArchetypeWeights weights,
        Func<IReadOnlyList<Permanent>, IReadOnlyList<Permanent>, double> scorer,
        List<(IReadOnlyList<Permanent> subset, double score, bool deep)> scored,
        bool deep, bool accompanied)
    {
        var noAttackScore = scorer(Array.Empty<Permanent>(), oppBlockers);
        CombatPlan best = CombatPlan.None;
        double bestScore = noAttackScore;
        scored.Add((Array.Empty<Permanent>(), noAttackScore, deep));

        var n = usable.Count;
        for (long mask = 1; mask < (1L << n); mask++)
        {
            var subset = new List<Permanent>();
            for (int i = 0; i < n; i++)
                if ((mask & (1L << i)) != 0) subset.Add(usable[i]);
            // CR 508.1c — not a declaration the bot can make: picking it would lose the whole attack to the repair.
            if (!accompanied && subset.Count == 1 && NeedsCompany(subset[0])) continue;

            var score = scorer(subset, oppBlockers);
            scored.Add((subset, score, deep));
            if (score > bestScore)
            {
                bestScore = score;
                best = new CombatPlan(
                    subset.Select(c => new AttackerDeclaration(c, opp)).ToList());
            }
        }
        return (best, bestScore);
    }

    private static void EmitDecision(
        Player self, Player opp,
        CombatPlan chosen, double chosenScore,
        IReadOnlyList<(IReadOnlyList<Permanent> subset, double score, bool deep)> scored,
        IReadOnlyList<Permanent> oppBlockers,
        bool usedDeep,
        IBotDecisionSink sink)
    {
        if (ReferenceEquals(sink, NullBotDecisionSink.Instance)) return;

        var chosenLabel = LabelFor(chosen);
        var alts = scored
            .Select(s => (label: LabelForSubset(s.subset), score: s.score))
            .Where(s => s.label != chosenLabel)
            .OrderByDescending(s => s.score)
            .Take(3)
            .Select(s => new BotDecisionAlternative(s.label, s.score))
            .ToList();

        var ctxFlags = new Dictionary<string, string>
        {
            ["selfLife"] = self.LifeTotal.ToString(),
            ["oppLife"] = opp.LifeTotal.ToString(),
            ["oppBlockers"] = oppBlockers.Count.ToString(),
            ["search"] = usedDeep ? "minimax" : "greedy",
            ["subsetsEvaluated"] = scored.Count.ToString(),
        };
        if (oppBlockers.Count == 0) ctxFlags["oppNoBlockers"] = "true";
        if (chosen.Attackers.Count == 0) ctxFlags["holdBack"] = "true";

        try
        {
            sink.Record(new BotDecision(
                DecisionType: "Combat.Attackers",
                Chosen: chosenLabel,
                ChosenScore: chosenScore,
                Alternatives: alts,
                Context: ctxFlags));
        }
        catch { /* observer fault must not abort engine */ }
    }

    private static string LabelFor(CombatPlan plan)
    {
        if (plan.Attackers.Count == 0) return "Attack:{}";
        var names = string.Join(",", plan.Attackers.Select(a => a.Attacker.Name));
        return $"Attack:{{{names}}}";
    }

    private static string LabelForSubset(IReadOnlyList<Permanent> subset)
    {
        if (subset.Count == 0) return "Attack:{}";
        return $"Attack:{{{string.Join(",", subset.Select(c => c.Name))}}}";
    }

    private static double ScoreSubsetGreedy(
        IReadOnlyList<Permanent> attackers,
        IReadOnlyList<Permanent> oppBlockers,
        ArchetypeWeights weights,
        Player defender,
        BlockLegalityMemo memo,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted)
    {
        var (botLifeLost, oppLifeLost, botPowerKilled, oppPowerKilled)
            = ProjectCombatGreedy(attackers, oppBlockers, memo, weights.Abilities, boosted, defender);
        return ScoreAttack(attackers.Count == 0 ? null : attackers[0].Controller, defender, botLifeLost, oppLifeLost, botPowerKilled, oppPowerKilled, weights);
    }

    private static double ScoreAttack(Player? self, Player defender, int botLifeLost, int oppLifeLost,
        double botPowerKilled, double oppPowerKilled, ArchetypeWeights weights)
    {
        // CR 510.3a and 704.5a: lethal to the last opponent ends the game before damage or death triggers resolve.
        if (self is not null && (botLifeLost > 0 || self.Game?.Services.Triggers.HasWatchedDepartures == true))
        {
            if (DamageEventCombatRisk.KillsLastOpponent(self, defender, oppLifeLost)) return SacrificeGain.Win;
            if (botLifeLost > 0 && botLifeLost >= self.LifeTotal) return -SacrificeGain.Win;
        }
        return CombatEval.Score(botLifeLost, oppLifeLost, botPowerKilled, oppPowerKilled, weights, defender.LifeTotal);
    }

    /// <summary>
    /// Enumerate every legal opponent block assignment and return the
    /// score the opponent would pick (minimum from the bot's view).
    /// Each blocker chooses one of: pass, or block attacker i (0..n-1).
    /// </summary>
    private static double ScoreSubsetMinimax(
        IReadOnlyList<Permanent> attackers,
        IReadOnlyList<Permanent> oppBlockers,
        ArchetypeWeights weights,
        Player defender,
        BlockLegalityMemo memo,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted)
    {
        var oppLifeBefore = defender.LifeTotal;
        if (attackers.Count == 0)
            return CombatEval.Score(0, 0, 0, 0, weights, oppLifeBefore);

        var assignment = new int[oppBlockers.Count]; // -1 = no block
        for (int i = 0; i < assignment.Length; i++) assignment[i] = -1;

        var attackerCount = attackers.Count;
        var blockerCount = oppBlockers.Count;
        int[]? limits = null;
        for (var a = 0; a < attackerCount; a++)
        {
            if (CombatDeclarationRules.MaxBlockers(attackers[a]) is not { } maximum || maximum >= blockerCount) continue;
            if (limits is null)
            {
                limits = new int[attackerCount];
                Array.Fill(limits, blockerCount);
            }
            limits[a] = maximum;
        }
        var counts = limits is null ? null : new int[attackerCount];
        double worstForBot = double.PositiveInfinity;
        bool anyEvaluated = false;

        // Each blocker picks among (attackerCount + 1) options:
        // option 0 = no block, options 1..attackerCount = block attacker (option-1).
        // Cap exponent to avoid runaway in pathological inputs.
        long totalCombos = 1;
        for (int i = 0; i < blockerCount; i++)
        {
            totalCombos *= (attackerCount + 1);
            if (totalCombos > 100_000) { totalCombos = -1; break; }
        }

        if (totalCombos < 0)
        {
            // Fall back to greedy if combos blow up (shouldn't happen with caps).
            return ScoreSubsetGreedy(attackers, oppBlockers, weights, defender, memo, boosted);
        }

        for (long combo = 0; combo < totalCombos; combo++)
        {
            long c = combo;
            for (int i = 0; i < blockerCount; i++)
            {
                assignment[i] = (int)(c % (attackerCount + 1)) - 1;
                c /= (attackerCount + 1);
            }

            // CR 509.1b — an assignment containing an illegal (blocker,
            // attacker) pair is not an option the opponent has; skip it
            // rather than scoring it (scoring would let phantom blocks
            // depress the bot's view of the attack).
            bool legal = true;
            if (counts is not null) Array.Clear(counts);
            for (int i = 0; i < blockerCount; i++)
            {
                var ai = assignment[i];
                if (ai >= 0 && (!memo.CanBlock(oppBlockers[i], attackers[ai])
                    || counts is not null && ++counts[ai] > limits![ai]))
                {
                    legal = false;
                    break;
                }
            }
            if (!legal) continue;

            var (botLifeLost, oppLifeLost, botKilled, oppKilled) =
                ProjectCombatWithAssignment(attackers, oppBlockers, assignment, weights.Abilities, boosted, memo.Combat, defender);
            var score = ScoreAttack(attackers[0].Controller, defender, botLifeLost, oppLifeLost, botKilled, oppKilled, weights);

            if (!anyEvaluated || score < worstForBot)
            {
                worstForBot = score;
                anyEvaluated = true;
            }
        }
        return worstForBot;
    }

    /// <summary>
    /// Greedy block projection: for each attacker (highest assignment first),
    /// pick the smallest-acceptable hard-block else a trade-block else
    /// unblocked. Pessimistic-ish but single-pass — does not enumerate
    /// alternative block assignments.
    /// </summary>
    private static (int botLifeLost, int oppLifeLost, double botPowerKilled, double oppPowerKilled)
        ProjectCombatGreedy(IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> oppBlockers,
            BlockLegalityMemo memo, double abilities,
            IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted, Player defender)
    {
        var ordered = attackers.OrderByDescending(c => boosted?[c].Damage ?? c.CombatDamagePower()).ToList();
        var avail = new List<Permanent>(oppBlockers);
        var watched = defender.Game?.Services.Triggers.HasWatchedDamage == true;
        var standing = StandingDamageForecast.Active(defender, includeSpendable: watched);
        var printedChanges = attackers.Count > 0 && BlockKeywordForecast.HasPrintedChanges(attackers[0]);
        var ring = attackers.Count > 0 && attackers[0].Controller?.Ring is { TemptCount: >= 3 };
        List<BlockerDeclaration>? projectedBlocks = standing || watched || printedChanges || ring || memo.Combat is not null ? [] : null;

        int oppLifeLost = 0;
        double botPowerKilled = 0, oppPowerKilled = 0;
        int botLifeLost = 0;

        foreach (var att in ordered)
        {
            var damage = boosted?[att].Damage ?? att.CombatDamagePower();
            var toughness = boosted?[att].Toughness ?? att.GetEffectiveToughness();
            Func<Permanent, int> outgoing = watched || standing || printedChanges ? Outgoing : static b => b.CombatDamagePower();
            // CR 509.1b — only legal (blocker, attacker) pairs may block.
            var blocker = avail.Where(b => memo.CanBlock(b, att) && (watched || printedChanges || standing
                ? Survives(b) : b.GetEffectiveToughness() > damage))
                               .OrderByDescending(outgoing).FirstOrDefault();
            if (blocker == null)
                blocker = avail.Where(b => memo.CanBlock(b, att) && (watched || printedChanges || standing
                    ? Kills(b) : b.CombatDamagePower() >= toughness))
                               .OrderByDescending(outgoing).FirstOrDefault();
            if (blocker == null)
            {
                if (projectedBlocks is not null) continue;
                oppLifeLost += damage;
                if (att.Controller is { } seat)
                {
                    var cost = DamageEventCombatRisk.ForecastOpenAttack(seat, att, damage, defender);
                    botLifeLost += cost.Life;
                    botPowerKilled += cost.Board;
                    if (cost.DestroysDealer) botPowerKilled += PermanentWorth.CombatLoss(att, abilities);
                }
                continue;
            }
            avail.Remove(blocker);
            if (projectedBlocks is not null)
            {
                projectedBlocks.Add(new(blocker, att));
                continue;
            }
            if (att.Controller is { } controller)
                botLifeLost += DamageEventCombatRisk.ForHit(controller, att, blocker, damage, attacking: att)
                    + DamageEventCombatRisk.ForHit(controller, blocker, att, BlockKeywordForecast.BlockerDamage(blocker, att), attacking: att);
            if (blocker.CombatDamagePower() >= toughness || WatchedDamageValue.DestroysDamaged(blocker, att, blocker.CombatDamagePower()))
                botPowerKilled += PermanentWorth.CombatLoss(att, abilities);
            if (damage >= blocker.GetEffectiveToughness() || WatchedDamageValue.DestroysDamaged(att, blocker, damage))
                oppPowerKilled += PermanentWorth.CombatLoss(blocker, abilities);

            bool Survives(Permanent candidate)
            {
                var duel = BlockKeywordForecast.ForPair(att, candidate);
                var left = duel.BlockToughness(candidate) - candidate.MarkedDamage;
                var hit = duel.AttackDamage(att, boosted is null ? null : damage, toughness);
                return !WatchedDamageValue.DestroysAfterDamage(att, candidate, hit)
                    && left > 0 && (CombatAbilities.HasIndestructible(candidate)
                    || hit < left && (hit == 0 || !CombatAbilities.HasDeathtouch(att)));
            }

            bool Kills(Permanent candidate)
            {
                var duel = BlockKeywordForecast.ForPair(att, candidate);
                var hit = duel.BlockDamage(candidate);
                return WatchedDamageValue.DestroysAfterDamage(candidate, att, hit)
                    || duel.AttackToughness(att, toughness) <= 0 || !CombatAbilities.HasIndestructible(att)
                    && (hit >= duel.AttackToughness(att, toughness) - att.MarkedDamage
                        || hit > 0 && CombatAbilities.HasDeathtouch(candidate));
            }

            int Outgoing(Permanent b) => BlockKeywordForecast.ForPair(att, b).BlockDamage(b);
        }
        return projectedBlocks is not null
            ? ProjectConditionalDamage(attackers, projectedBlocks, abilities, boosted, memo.Combat, defender)
            : (botLifeLost, oppLifeLost, botPowerKilled, oppPowerKilled);
    }

    private static (int, int, double, double) ProjectConditionalDamage(IReadOnlyList<Permanent> attackers,
        IReadOnlyList<BlockerDeclaration> blocks, double abilities,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted, StaticCombatPolicy.Projection? combat, Player defender)
    {
        var plan = new BlockPlan(blocks);
        var projection = combat?.WithBlocks(plan);
        var life = 0;
        var poison = 0;
        var board = 0.0;
        Action<WatchedDamageValue.Cost>? record = null;
        if (defender.Game?.Services.Triggers.HasWatchedDamage == true)
            record = cost => { life += cost.Life; poison += cost.Poison; board += cost.Board; };
        var active = attackers.FirstOrDefault()?.Controller;
        Action<Permanent, object, int>? arrived = active is not null && DamageEventCombatRisk.CanMatter(active)
            ? (source, target, amount) =>
            {
                life += DamageEventCombatRisk.ForArrival(active, source, target, amount);
                poison += DamageEventCombatRisk.MovedPoison(active, source, target, amount);
            } : null;
        var (through, attackersLost, blockersLost) = BlockCombatEval.ProjectDamage(plan, attackers,
            abilities: abilities, boosted: boosted, combat: projection, defendingPlayer: defender,
            recordDamage: arrived, recordWatchedCost: record, includeRingLoss: true);
        // CR 704.5c: poison that is lethal costs what lethal damage costs.
        if (active is not null && poison > 0 && active.PoisonCounters + poison >= Player.LethalPoisonCounters)
            life = Math.Max(life, active.LifeTotal);
        return (life, through, attackersLost + board, blockersLost);
    }

    /// <summary>
    /// Project combat outcome given an explicit block assignment.
    /// assignment[i] = -1 (blocker i passes) or j in [0, attackers.Count)
    /// (blocker i blocks attackers[j]). When multiple blockers stack on one
    /// attacker, their combined damage decides whether it dies.
    /// </summary>
    private static (int botLifeLost, int oppLifeLost, double botPowerKilled, double oppPowerKilled)
        ProjectCombatWithAssignment(
            IReadOnlyList<Permanent> attackers,
            IReadOnlyList<Permanent> oppBlockers,
            int[] assignment,
            double abilities,
            IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted,
            StaticCombatPolicy.Projection? combat, Player defender)
    {
        if (combat is not null || defender.Game?.Services.Triggers.HasWatchedDamage == true
            || StandingDamageForecast.Active(defender)
            || attackers.Count > 0 && attackers[0].Controller?.Ring is { TemptCount: >= 3 }
            || attackers.Count > 0 && BlockKeywordForecast.HasPrintedChanges(attackers[0]))
        {
            var blocks = new List<BlockerDeclaration>();
            for (var i = 0; i < assignment.Length; i++)
                if (assignment[i] >= 0)
                    blocks.Add(new(oppBlockers[i], attackers[assignment[i]]));
            return ProjectConditionalDamage(attackers, blocks, abilities, boosted, combat, defender);
        }

        int oppLifeLost = 0;
        double botPowerKilled = 0, oppPowerKilled = 0;
        int botLifeLost = 0;

        // For each attacker: collect its blockers, compute damage swap.
        // Attacker assigns damage across its blockers in best-for-bot
        // order (kills as many blockers as possible). Even with non-optimal
        // damage assignment by the bot, in this leaf model we assume the
        // bot allocates optimally — opp can already pick the worst block
        // assignment, so we don't double-penalize.
        for (int ai = 0; ai < attackers.Count; ai++)
        {
            var att = attackers[ai];
            var blockersForThis = new List<Permanent>();
            for (int bi = 0; bi < assignment.Length; bi++)
                if (assignment[bi] == ai) blockersForThis.Add(oppBlockers[bi]);

            if (blockersForThis.Count == 0)
            {
                var hit = boosted?[att].Damage ?? att.CombatDamagePower();
                oppLifeLost += hit;
                if (att.Controller is { } seat)
                {
                    var cost = DamageEventCombatRisk.ForecastOpenAttack(seat, att, hit, defender);
                    botLifeLost += cost.Life;
                    botPowerKilled += cost.Board;
                    if (cost.DestroysDealer) botPowerKilled += PermanentWorth.CombatLoss(att, abilities);
                }
                continue;
            }

            // Sum blocker damage → does it kill attacker?
            var totalBlockerDamage = blockersForThis.Sum(b => b.CombatDamagePower());
            if (totalBlockerDamage >= (boosted?[att].Toughness ?? att.GetEffectiveToughness())
                || blockersForThis.Any(blocker => WatchedDamageValue.DestroysDamaged(blocker, att,
                    BlockKeywordForecast.BlockerDamage(blocker, att))))
                botPowerKilled += PermanentWorth.CombatLoss(att, abilities);

            // Bot allocates the attacker's damage across blockers; pick blockers in
            // ascending toughness order, killing as many as possible.
            int remaining = (boosted?[att].Damage ?? att.CombatDamagePower());
            foreach (var blk in blockersForThis.OrderBy(b => b.GetEffectiveToughness()))
            {
                if (att.Controller is { } seat)
                    botLifeLost += DamageEventCombatRisk.ForHit(seat, att, blk, Math.Min(remaining, blk.GetEffectiveToughness()), attacking: att)
                        + DamageEventCombatRisk.ForHit(seat, blk, att, BlockKeywordForecast.BlockerDamage(blk, att), attacking: att);
                var toughness = blk.GetEffectiveToughness();
                if (remaining >= toughness || WatchedDamageValue.DestroysDamaged(att, blk, remaining))
                    oppPowerKilled += PermanentWorth.CombatLoss(blk, abilities);
                if (remaining < toughness) break;
                remaining -= toughness;
            }
        }
        return (botLifeLost, oppLifeLost, botPowerKilled, oppPowerKilled);
    }
}
