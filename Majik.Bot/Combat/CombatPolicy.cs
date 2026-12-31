using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
// Aliased: importing all of Majik.Core.Combat would make BlockerDeclaration
// ambiguous with Majik.Core.Players.Agents.BlockerDeclaration (the bot's type).
using BlockLegality = Majik.Core.Combat.BlockLegality;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using CombatAbilities = Majik.Core.Combat.CombatAbilities;

namespace Majik.Bot.Combat;

public sealed class CombatPolicy
{
    private readonly ArchetypeWeights _weights;
    private readonly int _workBudget;
    private readonly IBotDecisionSink _sink;

    /// <param name="workBudget">Block assignments the attack search's exact
    /// pass may score (<see cref="CombatSearch.DefaultWorkBudget"/>). Work,
    /// not time, so the same state gives the same plan under any load.</param>
    public CombatPolicy(ArchetypeWeights weights, int workBudget = CombatSearch.DefaultWorkBudget, IBotDecisionSink? sink = null)
    {
        _weights = weights;
        _workBudget = workBudget;
        _sink = sink ?? NullBotDecisionSink.Instance;
    }

    public CombatPlan PickAttackers(GameContext ctx, Player self, IReadOnlyList<Permanent> eligible)
    {
        if (eligible.Count == 0) return CombatPlan.None;
        if (OpponentThreat.IsTable(ctx))
            return TableAttacks.Plan(ctx, self, eligible, _weights, _workBudget, _sink);
        var (plan, _) = CombatSearch.FindBestAttackPlan(ctx, self, eligible, _weights, _workBudget, _sink);
        return plan;
    }

    /// <summary>
    /// Greedy blocker selection — for each attacker (highest assignment first),
    /// pick the smallest hard-block from <paramref name="eligible"/>.
    /// A death trigger can pay for a trade, or make a safe kill costly unless the whole attack is lethal. Alternatives surfaced
    /// to the sink are constructed by enumerating "what if we'd picked
    /// a different blocker for this attacker" so a human reader can see
    /// the candidate set the bot weighed.
    /// </summary>
    public BlockPlan PickBlockers(
        GameContext ctx, Player self,
        IReadOnlyList<Permanent> attackers,
        IReadOnlyList<Permanent> eligible)
    {
        if (attackers.Count == 0 || eligible.Count == 0) return BlockPlan.None;
        var capacity = SurvivalBlocks.ExtraCapacity(attackers.Count, eligible, ctx.BlockDeclaration?.Effects);
        var lifeAttackers = OpponentThreat.IsTable(ctx) || capacity is not null
            ? attackers.Where(a => ctx.Combat?.DefenderOf(a) is not Permanent).ToList()
            : null;
        var plan = GreedyBlocks(self, attackers, eligible, capacity, lifeAttackers);
        plan = ctx.BlockDeclaration is null
            ? LegalBlocks.Ensure(plan, attackers, eligible)
            : LegalBlocks.Ensure(ctx, plan);
        EmitDecision(ctx, self, attackers, eligible, plan);
        return plan;
    }

    internal static BlockPlan GreedyBlocks(
        Player defender, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligible,
        Dictionary<Permanent, int>? capacity, IReadOnlyList<Permanent>? lifeAttackers)
    {
        var blockers = new List<BlockerDeclaration>();
        var avail = new List<Permanent>(eligible);
        var remaining = capacity is null ? null : new Dictionary<Permanent, int>(capacity);
        var incoming = capacity is null ? null : new Dictionary<Permanent, int>();
        var standing = StandingDamageForecast.Active(defender);
        var watches = CombatHitValue.CanMatter(defender);
        var ordered = watches ? RankWatchedAttackers(defender, attackers, lifeAttackers)
            : attackers.OrderByDescending(static a => a.CombatDamagePower());
        foreach (var att in ordered)
        {
            // CR 509.1b — only legal (blocker, attacker) pairs may block.
            var legal = avail.Where(candidate => BlockLegality.CanBlock(candidate, att, null)
                && !DamageEventCombatRisk.BlockLoses(defender, candidate, att));
            var projected = DamageReceivedWorth.CanMatter(defender)
                ? legal.ToDictionary(blocker => blocker, blocker => DamageReceivedWorth.OfSafeBlock(blocker, att, PriorDamage(blocker)))
                : null;
            var safe = projected is null ? legal.Where(Survives) : projected.Keys.Where(Survives);
            var blocker = projected is null && !standing
                ? safe.OrderByDescending(static b => b.CombatDamagePower()).FirstOrDefault()
                : safe.OrderByDescending(b => BlockPower(b) + (projected?[b].GetValueOrDefault() ?? 0)).FirstOrDefault();
            var attackerPayoff = TokenTriggerValue.DeathBatchPoints(att);
            if (blocker is not null && attackerPayoff > 0 && attackerPayoff > PermanentWorth.Points(att)
                && KillsAttacker(blocker, att) && !SurvivalBlocks.Kills(defender, attackers, []))
                blocker = safe.Where(b => !KillsAttacker(b, att))
                    .OrderByDescending(BlockPower).FirstOrDefault();
            blocker ??= ProfitableDeathTrade(avail, att, attackerPayoff, incoming);
            if (watches && blocker is null && !CombatAbilities.HasTrample(att) && (lifeAttackers?.Contains(att) ?? true))
            {
                var cost = CombatHitBlockValue.Unblocked(defender, att).Points;
                if (cost > CreatureSacrificeActivationPolicy.PointsPerCard)
                    blocker = legal.Where(b => cost > CreatureSacrificeActivationPolicy.PointsPerCard + PermanentWorth.Points(b))
                        .MinBy(b => PermanentWorth.Points(b));
            }
            if (blocker == null) continue;
            blockers.Add(new BlockerDeclaration(blocker, att));
            if (remaining is null || (remaining[blocker] = remaining.GetValueOrDefault(blocker, 1) - 1) == 0)
                avail.Remove(blocker);
            else
                incoming![blocker] = incoming.GetValueOrDefault(blocker) + AttackHit(att, blocker);

            bool Survives(Permanent candidate)
            {
                if (projected is not null) return projected[candidate].HasValue;
                var left = BlockKeywordForecast.BlockerToughness(candidate, att) - PriorDamage(candidate);
                if (!standing) return left > att.CombatDamagePower();
                return left > 0 && !CanKill(att, AttackHit(att, candidate), candidate, left);
            }

            double BlockPower(Permanent candidate) => standing
                ? StandingDamageForecast.Combat(att, candidate, att, BlockKeywordForecast.BlockerDamage(candidate, att))
                : candidate.CombatDamagePower();

            int PriorDamage(Permanent candidate) => incoming?.GetValueOrDefault(candidate) ?? 0;
        }

        // At a table or with extra capacity, spend spare blocks to survive.
        if (lifeAttackers is null && watches) lifeAttackers = attackers;
        return new BlockPlan(lifeAttackers is null ? blockers
            : SurvivalBlocks.Complete(defender, lifeAttackers, blockers, avail, new BlockLegalityMemo(), capacity: capacity));
    }

    private static IOrderedEnumerable<Permanent> RankWatchedAttackers(Player defender, IReadOnlyList<Permanent> attackers,
        IReadOnlyList<Permanent>? lifeAttackers) => attackers.OrderByDescending(attacker =>
            attacker.CombatDamagePower() + ((lifeAttackers?.Contains(attacker) ?? true)
                ? CombatHitBlockValue.Unblocked(defender, attacker).Points : 0));

    private static Permanent? ProfitableDeathTrade(List<Permanent> available, Permanent attacker, double attackerPayoff,
        Dictionary<Permanent, int>? incoming)
    {
        Permanent? best = null;
        var bestGain = 0.0;
        foreach (var blocker in available)
        {
            var payoff = TokenTriggerValue.DeathBatchPoints(blocker);
            if (payoff == 0 || incoming?.ContainsKey(blocker) == true || !BlockLegality.CanBlock(blocker, attacker, null)
                || !KillsBlocker(attacker, blocker) || !KillsAttacker(blocker, attacker)
                || StrikesFirst(blocker) != StrikesFirst(attacker)) continue;

            var gain = PermanentWorth.Points(attacker) - attackerPayoff + payoff - PermanentWorth.Points(blocker);
            if (gain <= bestGain) continue;
            best = blocker;
            bestGain = gain;
        }
        return best;
    }

    // CR 702.25a, 704.5f: flanking has resolved before damage is dealt, and no toughness left is no destruction.
    private static bool KillsBlocker(Permanent attacker, Permanent blocker)
    {
        var toughness = BlockKeywordForecast.BlockerToughness(blocker, attacker);
        return toughness <= 0 || CanKill(attacker, AttackHit(attacker, blocker), blocker, toughness);
    }

    private static int AttackHit(Permanent attacker, Permanent blocker) =>
        StandingDamageForecast.Combat(attacker, blocker, blocker, attacker.CombatDamagePower());

    private static bool KillsAttacker(Permanent blocker, Permanent attacker) =>
        CanKill(blocker, StandingDamageForecast.Combat(attacker, blocker, attacker, BlockKeywordForecast.BlockerDamage(blocker, attacker)),
            attacker, attacker.GetEffectiveToughness());

    private static bool CanKill(Permanent source, int damage, Permanent target, int toughness) => damage > 0
        && !CombatAbilities.HasIndestructible(target)
        && (CombatAbilities.HasDeathtouch(source) || damage >= toughness);

    private static bool StrikesFirst(Permanent creature) => CombatAbilities.HasFirstStrike(creature)
        || CombatAbilities.HasDoubleStrike(creature);

    private void EmitDecision(
        GameContext ctx, Player self,
        IReadOnlyList<Permanent> attackers,
        IReadOnlyList<Permanent> eligible,
        BlockPlan chosen)
    {
        if (ReferenceEquals(_sink, NullBotDecisionSink.Instance)) return;

        var chosenLabel = LabelFor(chosen);
        var chosenScore = ScoreBlockPlan(chosen);

        // Alternatives: for each attacker that received a block, swap in
        // the next-best legal blocker (if any) to surface the runner-up
        // pairing. Also include "no block at all" as a baseline.
        var alts = new List<BotDecisionAlternative>();
        var usedAlt = new HashSet<string>();

        foreach (var decl in chosen.Blockers)
        {
            var alternativeBlocker = eligible
                .Where(b => !ReferenceEquals(b, decl.Blocker)
                    && b.GetEffectiveToughness() > decl.Attacker.CombatDamagePower()
                    && !chosen.Blockers.Any(d => ReferenceEquals(d.Blocker, b)))
                .OrderByDescending(b => b.CombatDamagePower())
                .FirstOrDefault();
            if (alternativeBlocker != null)
            {
                var label = $"Swap:{decl.Attacker.Name}<-{alternativeBlocker.Name}";
                if (usedAlt.Add(label))
                {
                    alts.Add(new BotDecisionAlternative(
                        label,
                        chosenScore - 0.5));   // rough proxy: runner-up by damage
                }
            }
        }

        // Always offer "no block" as a baseline alternative so the reader
        // sees what we'd have absorbed by letting damage through.
        var noBlockLabel = "Block:{}";
        if (chosenLabel != noBlockLabel && usedAlt.Add(noBlockLabel))
        {
            alts.Add(new BotDecisionAlternative(
                noBlockLabel,
                ScoreBlockPlan(BlockPlan.None)));
        }
        alts = alts.OrderByDescending(a => a.Score).Take(3).ToList();

        var ctxFlags = new Dictionary<string, string>
        {
            ["turn"] = ctx.TurnNumber.ToString(),
            ["phase"] = ctx.CurrentPhase?.ToString() ?? "null",
            ["selfLife"] = self.LifeTotal.ToString(),
            ["attackerCount"] = attackers.Count.ToString(),
            ["eligibleBlockers"] = eligible.Count.ToString(),
            ["blocksAssigned"] = chosen.Blockers.Count.ToString(),
        };
        var unblockedPower = attackers.Sum(a => a.CombatDamagePower())
            - chosen.Blockers.Select(b => b.Attacker).Distinct().Sum(a => a.CombatDamagePower());
        if (unblockedPower >= self.LifeTotal) ctxFlags["lethalIncoming"] = "true";
        if (chosen.Blockers.Count == 0) ctxFlags["takeFullDamage"] = "true";

        try
        {
            _sink.Record(new BotDecision(
                DecisionType: "Combat.Blockers",
                Chosen: chosenLabel,
                ChosenScore: chosenScore,
                Alternatives: alts,
                Context: ctxFlags));
        }
        catch { /* observer fault must not abort engine */ }
    }

    /// <summary>
    /// Rough plan score — higher is better for the blocking player.
    /// Sums blocked-attacker power (damage prevented) minus a fractional
    /// penalty for trades. Used only to give the sink a comparable scalar
    /// across the chosen plan and its alternatives — not authoritative
    /// game-state EV.
    /// </summary>
    private static double ScoreBlockPlan(BlockPlan plan)
    {
        double prevented = plan.Blockers.Select(d => d.Attacker).Distinct().Sum(a => (double)a.CombatDamagePower());
        double tradePenalty = plan.Blockers.GroupBy(d => d.Blocker)
            .Where(blocks => blocks.Key.GetEffectiveToughness() <= blocks.Sum(d => d.Attacker.CombatDamagePower()))
            .Sum(blocks => blocks.Key.GetEffectiveToughness() * 0.5);
        return prevented - tradePenalty;
    }

    private static string LabelFor(BlockPlan plan)
    {
        if (plan.Blockers.Count == 0) return "Block:{}";
        var parts = plan.Blockers.Select(d => $"{d.Blocker.Name}->{d.Attacker.Name}");
        return $"Block:{{{string.Join(",", parts)}}}";
    }
}
