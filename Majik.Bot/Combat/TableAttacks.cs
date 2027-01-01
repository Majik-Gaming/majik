using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using BlockerDeclaration = Majik.Core.Players.Agents.BlockerDeclaration;

namespace Majik.Bot.Combat;

/// <summary>
/// The attack declaration at a table of three or more seats (#4784, CR 802):
/// <list type="number">
/// <item>every opponent the bot can kill through their blockers is attacked
/// with enough to do it, the biggest threat first;</item>
/// <item>the other attackers go where <see cref="CombatSearch"/>'s attack is
/// worth most after weighting by <see cref="OpponentThreat"/>;</item>
/// <item>attackers are called back while the opponents left, who all take a
/// turn before the bot untaps again, could kill it between them. A bot that
/// dies with every creature at home keeps its attack.</item>
/// </list>
/// Everything is read from the board, so the same position gives the same plan.
/// </summary>
internal static class TableAttacks
{
    public static CombatPlan Plan(
        GameContext ctx, Player self, IReadOnlyList<Permanent> eligible,
        ArchetypeWeights weights, int workBudget, IBotDecisionSink sink)
    {
        var ranked = OpponentThreat.Rank(ctx, self);
        if (ranked.Count == 0) return CombatPlan.None;

        var memo = new BlockLegalityMemo();
        var pump = AttackerPumpForecast.For(self);
        var watched = AttackRewardPolicy.WatchDeclaration(self);
        var life = self.LifeTotal;
        var free = eligible.Where(c => watched is not null || pump is not null || OpponentThreat.AttackDamage(c) > 0
            || GraveyardReturnPolicy.AttackOffers(c).Count > 0).ToList();
        var declared = new List<(Permanent Attacker, Player Defender)>();
        var finished = new HashSet<Player>(ReferenceEqualityComparer.Instance);

        // CR 508.1b-c, 802.3a — who each creature may attack.
        var request = ctx.AttackDeclaration;
        var legalDefenders = request?.Defenders;
        bool MayAttack(Permanent attacker, Player defender) =>
            legalDefenders is null || CombatDeclarationRules.DefendersFor(attacker, legalDefenders, request!.Effects).Contains(defender);

        foreach (var (opponent, _) in ranked)
        {
            if (KillingAttack(self, opponent, free.Where(a => MayAttack(a, opponent)), memo, pump, watched, life) is not { } killers) continue;
            declared.AddRange(killers.Select(a => (a, opponent)));
            if (watched is not null) life -= killers.Sum(attacker => watched.ForAttack(attacker, opponent).LifeCost);
            free.RemoveAll(killers.Contains);
            finished.Add(opponent);
        }

        // CR 506.5 — a killer that can't attack alone takes the smallest creature that can go with it.
        if (declared is [var (lone, prey)] && CombatSearch.NeedsCompany(lone)
            && free.Where(a => MayAttack(a, prey) && Accepts(a, prey)).MinBy(OpponentThreat.AttackDamage) is { } company)
        {
            declared.Add((company, prey));
            if (watched is not null) life -= watched.ForAttack(company, prey).LifeCost;
            free.Remove(company);
        }

        var rewards = AttackRewardPolicy.ByDefender(ctx, self);
        var initiative = Majik.Core.Players.Agents.BotPolicies.DungeonChoices.InitiativePrey(self);
        HashSet<ICard>? committedReturns = null;
        foreach (var attack in declared)
            GraveyardReturnPolicy.ReserveBest(GraveyardReturnPolicy.AttackOffers(attack.Attacker), ref committedReturns);
        var top = ranked[0].Score;
        var open = ranked.Where(r => !finished.Contains(r.Opponent)).ToList();
        while (free.Count > 0 && open.Count > 0)
        {
            (int Index, CombatPlan Plan, double Value)? best = null;
            for (var i = 0; i < open.Count; i++)
            {
                var opponent = open[i].Opponent;
                var (plan, score) = CombatSearch.FindBestAttackPlan(
                    self, opponent, free.Where(a => MayAttack(a, opponent)).ToList(), weights, workBudget,
                    out var triggerReward, accompanied: declared.Count > 0, committedReturns: committedReturns,
                    watched: watched, lifeRemaining: life);
                if (plan.Attackers.Count == 0) continue;
                var reward = rewards?.GetValueOrDefault(opponent) ?? 0;
                if (opponent == initiative)
                    reward += Majik.Core.Players.Agents.BotPolicies.DungeonChoices.InitiativeReward(opponent, plan.Attackers);
                // Weight combat by its defender. Trigger rewards already account for who receives them, and so does
                // what an attack does to the player it names.
                var aimed = watched is null ? 0 : plan.Attackers.Sum(a => watched.ForAttack(a.Attacker, opponent).AimValue);
                var value = (score - triggerReward - aimed) * open[i].Score / top + triggerReward + aimed + reward;
                if (best is null || value > best.Value.Value) best = (i, plan, value);
            }

            if (best is not { } chosen) break;
            var defender = open[chosen.Index].Opponent;
            declared.AddRange(chosen.Plan.Attackers.Select(a => (a.Attacker, defender)));
            if (watched is not null) life -= chosen.Plan.Attackers.Sum(a => watched.ForAttack(a.Attacker, defender).LifeCost);
            foreach (var attack in chosen.Plan.Attackers)
                GraveyardReturnPolicy.ReserveBest(GraveyardReturnPolicy.AttackOffers(attack.Attacker), ref committedReturns);
            free.RemoveAll(c => chosen.Plan.Attackers.Any(a => ReferenceEquals(a.Attacker, c)));
            open.RemoveAt(chosen.Index);
        }

        var calledBack = KeepBlockersHome(ctx, self, declared, finished, memo, pump);
        EmitDecision(self, ranked, declared, calledBack, sink);
        return new CombatPlan(declared.Select(d => new AttackerDeclaration(d.Attacker, d.Defender)).ToList());

        bool Accepts(Permanent attacker, Player defender) => watched is null
            || watched.ForAttack(attacker, defender) is var value && !value.Removes(attacker)
                && (value.LifeCost == 0 || value.LifeCost < life);
    }

    private static List<Permanent> UntappedCreatures(Player player) =>
        player.Zones.Battlefield.GetCards().Creatures().Where(c => !c.IsTapped).ToList();

    /// <summary>
    /// The creatures among <paramref name="attackers"/> that kill
    /// <paramref name="defender"/> however they block, biggest first, or null
    /// when they cannot.
    /// </summary>
    private static List<Permanent>? KillingAttack(
        Player self, Player defender, IEnumerable<Permanent> attackers, BlockLegalityMemo memo, AttackerPumpForecast? pump,
        WatchedCombatForecast? watched, int life)
    {
        var pressure = 0;
        var blockers = UntappedCreatures(defender);
        var attack = new List<Permanent>();
        var forecastsTriggers = DamageEventCombatRisk.CanMatter(self);
        foreach (var attacker in attackers.OrderByDescending(OpponentThreat.AttackDamage))
        {
            // Finishing one opponent at the table leaves damage triggers to resolve (CR 510.3a).
            if (forecastsTriggers && DamageEventCombatRisk.KeepsAttackerHome(self, attacker, attack, blockers, defender)) continue;
            if (AttackRewardPolicy.OnOpenHit(attacker, defender) <= -SacrificeGain.Win / 2) continue;
            if (watched is not null)
            {
                var value = watched.ForAttack(attacker, defender);
                if (value.Removes(attacker) || value.LifeCost > 0 && value.LifeCost >= life) continue;
                if (value.DefenderPressure == 0 && attacker.CombatDamagePower() == 0 && pump is null) continue;
                life -= value.LifeCost;
                pressure += value.DefenderPressure;
            }
            attack.Add(attacker);
            if (pressure > 0 && pressure >= defender.LifeTotal
                || KillsThroughBlocks(defender, attack, attack, blockers, memo, pump)) return attack;
        }
        return null;
    }

    /// <summary>Whether <paramref name="attack"/>, a part of what is <paramref name="sent"/>
    /// this combat, still kills when each blocker is put in front of the most damage it can stop.</summary>
    private static bool KillsThroughBlocks(
        Player defender, IReadOnlyList<Permanent> attack, IReadOnlyList<Permanent> sent, IReadOnlyList<Permanent> blockers,
        BlockLegalityMemo memo, AttackerPumpForecast? pump)
    {
        StaticCombatPolicy.Projection? combat = null;
        var boosted = pump?.Project(sent, out combat);
        memo.Project(combat);
        if (SurvivalBlocks.ExtraCapacity(attack.Count, blockers) is not null)
            return BlockCombatEval.ForecastPlans(defender, attack, blockers, combat: combat)
                .All(plan => SurvivalBlocks.KillsWithSharedBlocks(defender, attack, plan, boosted, combat));

        var blocks = new List<BlockerDeclaration>();
        // The blockers that can block fewest are used first, so a flyer's only
        // blocker is not spent on a ground creature.
        var left = blockers.OrderBy(b => attack.Count(a => memo.CanBlock(b, a))).ToList();
        var order = attack.OrderByDescending(a => AttackerPumpForecast.UnblockedDamage(a, boosted)).ToList();
        foreach (var attacker in order) SurvivalBlocks.TryBlock(attacker, blocks, left, memo);
        // The blockers still free soak up trample damage (CR 702.19b).
        foreach (var attacker in order.Where(CombatAbilities.HasTrample))
        {
            while (SurvivalBlocks.Through(attacker, blocks, boosted) > 0
                && SurvivalBlocks.TryBlock(attacker, blocks, left, memo)) { }
        }
        // The defender may do better by stopping what kills rather than what
        // hits hardest: the one poison attacker, or a lethal commander.
        return SurvivalBlocks.Kills(defender, attack, blocks, boosted: boosted)
            && SurvivalBlocks.Kills(defender, attack,
                SurvivalBlocks.Complete(defender, attack, [], blockers, memo, boosted: boosted), boosted: boosted);
    }

    /// <summary>Removes attackers from <paramref name="declared"/> until the
    /// bot lives through the opponents' turns; returns how many.</summary>
    private static int KeepBlockersHome(
        GameContext ctx, Player self, List<(Permanent Attacker, Player Defender)> declared,
        IReadOnlySet<Player> finished, BlockLegalityMemo memo, AttackerPumpForecast? pump)
    {
        if (declared.Count == 0) return 0;
        // The board is the same for every declaration weighed here, so each player's forecast is made once.
        var returns = OpponentThreat.Others(ctx, self).ToDictionary(player => player, AttackerPumpForecast.For);
        // A token that leaves this turn blocks nobody in the next one.
        var staying = UntappedCreatures(self).Where(c => !BriefTokenPolicy.LeavesThisTurn(c)).ToList();
        if (!DiesToReturn(ctx, self, declared, staying, memo, pump, returns)) return 0;
        // Nothing to save: dead even with everyone at home.
        if (DiesToReturn(ctx, self, [], staying, memo, pump, returns)) return 0;

        var calledBack = 0;
        while (declared.Count > 0 && DiesToReturn(ctx, self, declared, staying, memo, pump, returns))
        {
            // The one whose staying home saves the bot; among equals, one that
            // is not finishing a player off, then the one that attacks for least.
            var pick = -1;
            (bool StillDies, bool Finishing, int Damage) best = default;
            for (var i = 0; i < declared.Count; i++)
            {
                if (CombatAbilities.HasVigilance(declared[i].Attacker) || !staying.Contains(declared[i].Attacker)) continue;
                var rest = declared.Where((_, j) => j != i).ToList();
                var value = (DiesToReturn(ctx, self, rest, staying, memo, pump, returns), finished.Contains(declared[i].Defender),
                    OpponentThreat.AttackDamage(declared[i].Attacker));
                if (pick < 0 || value.CompareTo(best) < 0) (pick, best) = (i, value);
            }

            if (pick < 0) break;
            declared.RemoveAt(pick);
            calledBack++;
        }
        return calledBack;
    }

    /// <summary>
    /// Whether the opponents' attacks before the bot's next untap step kill it,
    /// each attacking it with everything: the creatures it sends now stay
    /// tapped (unless they have vigilance, CR 702.20b) and an opponent the
    /// declaration kills attacks no more. The bot blocks to keep its creatures
    /// where it can, and gives them up where it must.
    /// </summary>
    private static bool DiesToReturn(
        GameContext ctx, Player self, IReadOnlyList<(Permanent Attacker, Player Defender)> declared,
        IReadOnlyList<Permanent> staying, BlockLegalityMemo memo, AttackerPumpForecast? pump,
        IReadOnlyDictionary<Player, AttackerPumpForecast?> returns)
    {
        var home = staying
            .Where(c => CombatAbilities.HasVigilance(c) || !declared.Any(d => ReferenceEquals(d.Attacker, c)))
            .ToList();
        var taken = new OpponentThreat.Harm();
        var sent = declared.Select(d => d.Attacker).ToList();
        foreach (var opponent in OpponentThreat.Others(ctx, self))
        {
            var mine = declared.Where(d => ReferenceEquals(d.Defender, opponent)).Select(d => d.Attacker).ToList();
            if (mine.Count > 0 && KillsThroughBlocks(opponent, mine, sent, UntappedCreatures(opponent), memo, pump)) continue;

            var able = opponent.Zones.Battlefield.GetCards().Creatures()
                .Where(c => OpponentThreat.CanAttackSeat(c, self)).ToList();
            StaticCombatPolicy.Projection? combat = null;
            var returned = returns[opponent]?.Project(able, out combat);
            memo.Project(combat);
            var attackers = able.Where(c => AttackerPumpForecast.UnblockedDamage(c, returned) > 0)
                .OrderByDescending(c => AttackerPumpForecast.UnblockedDamage(c, returned))
                .ToList();

            // Blocks that keep the blocker first.
            var blocks = new List<BlockerDeclaration>();
            var spare = home.ToList();
            foreach (var attacker in attackers)
            {
                // One creature does not block a menace attacker (CR 702.111b).
                if (CombatDeclarationRules.MinBlockers(attacker) > 1) continue;
                if (spare.FirstOrDefault(b => memo.CanBlock(b, attacker)
                        && Survives(b, attacker)) is not { } blocker) continue;
                blocks.Add(new BlockerDeclaration(blocker, attacker));
                spare.Remove(blocker);
            }

            var full = SurvivalBlocks.Complete(self, attackers, blocks, spare, memo, taken, boosted: returned);
            if (SurvivalBlocks.Kills(self, attackers, full, taken, returned)) return true;

            taken += SurvivalBlocks.Taken(attackers, full, returned, self);
            // The creatures given up are gone for the next opponent's turn.
            foreach (var block in full)
            {
                if (!Survives(block.Blocker, block.Attacker)) home.Remove(block.Blocker);
            }

            bool Survives(Permanent blocker, Permanent attacker)
            {
                var duel = BlockKeywordForecast.ForPair(attacker, blocker);
                var hit = duel.AttackDamage(attacker, returned?[attacker].Damage, returned?[attacker].Toughness);
                return duel.BlockToughness(blocker) > hit;
            }
        }
        return false;
    }

    private static void EmitDecision(
        Player self, IReadOnlyList<OpponentThreat.Rating> ranked,
        IReadOnlyList<(Permanent Attacker, Player Defender)> declared, int calledBack, IBotDecisionSink sink)
    {
        if (ReferenceEquals(sink, NullBotDecisionSink.Instance)) return;

        var chosen = $"Attack:{{{string.Join(",", declared.Select(d => $"{d.Attacker.Name}->{d.Defender.Name}"))}}}";
        var flags = new Dictionary<string, string>
        {
            ["selfLife"] = self.LifeTotal.ToString(),
            ["threat"] = string.Join(",", ranked.Select(r =>
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{r.Opponent.Name}:{r.Score:0.0}"))),
            ["calledBack"] = calledBack.ToString(),
        };

        try
        {
            sink.Record(new BotDecision(
                DecisionType: "Combat.Attackers",
                Chosen: chosen,
                ChosenScore: declared.Sum(d => OpponentThreat.AttackDamage(d.Attacker)),
                Alternatives: [],
                Context: flags));
        }
        catch { /* observer fault must not abort engine */ }
    }
}
