using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using BlockerDeclaration = Majik.Core.Players.Agents.BlockerDeclaration;

namespace Majik.Bot.Combat;

/// <summary>
/// What an attack costs the player attacked, and the blocks that give up a
/// creature to stay in the game (#4784). The one reading of both: the bot's
/// blocks at a table, the attack that finishes a player off, and the return
/// attack the bot keeps blockers home for.
/// </summary>
internal static class SurvivalBlocks
{
    public static Dictionary<Permanent, int>? ExtraCapacity(
        int attackerCount, IReadOnlyList<Permanent> blockers, ContinuousEffectsService? effects = null)
    {
        if (attackerCount < 2) return null;
        Dictionary<Permanent, int>? result = null;
        foreach (var blocker in blockers)
        {
            var layers = effects ?? blocker.ActiveEffects;
            if (layers is null) continue;
            var capacity = (int)Math.Min(attackerCount, layers.BlockingCapacity(blocker) ?? attackerCount);
            if (capacity > 1) (result ??= new())[blocker] = capacity;
        }
        return result;
    }

    public static BlockPlan Cover(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> blockers, Dictionary<Permanent, int> capacity,
        IReadOnlyList<Permanent>? lifeAttackers)
    {
        var blocks = new List<BlockerDeclaration>();
        var remaining = new Dictionary<Permanent, int>(capacity);
        var left = blockers.OrderByDescending(b => capacity.GetValueOrDefault(b, 1)).ToList();
        var memo = new BlockLegalityMemo();
        foreach (var attacker in attackers.OrderByDescending(a => lifeAttackers?.Contains(a) ?? true)
                     .ThenByDescending(OpponentThreat.AttackDamage))
            TryBlock(attacker, blocks, left, memo, remaining);
        return new BlockPlan(blocks);
    }

    /// <summary>The combat damage <paramref name="attacker"/> gets through its
    /// blockers: all of it unblocked, or with fewer blockers than may block it
    /// (menace, CR 702.111b); the excess over their toughness with trample
    /// (CR 702.19b), once flanking and rampage have resolved (CR 702.23b, 702.25a); otherwise none (CR 509.1h).
    /// With a <paramref name="defender"/>, what a standing shield lets reach that player (CR 615.1).</summary>
    public static int Through(Permanent attacker, IReadOnlyList<BlockerDeclaration> blocks,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null, Player? defender = null)
    {
        // Damage to a blocker may reach its player instead (CR 614.9).
        if (defender is not null && boosted is null && (BlockKeywordForecast.HasPrintedChanges(attacker)
            || StandingDamageForecast.Active(defender) && CombatAbilities.HasTrample(attacker)
            || defender.Replacements?.HasDamageRedirectionToAPlayer() == true))
        {
            var source = attacker;
            var pairs = blocks.Where(block => block.Attacker == source).ToArray();
            if (pairs.Length >= CombatDeclarationRules.MinBlockers(attacker))
                return CombatExchangeForecast.Play(defender, [attacker], new BlockPlan(pairs)).Hits
                    .Where(hit => hit.Recipient == defender).Sum(hit => hit.Amount);
        }

        var blockers = 0;
        var soaked = 0;
        var changes = BlockKeywordForecast.HasPrintedChanges(attacker) ? BlockKeywordForecast.ForPlan(blocks) : null;
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (!ReferenceEquals(block.Attacker, attacker)) continue;
            blockers++;
            soaked += Math.Max(0, changes is null
                ? block.Blocker.GetEffectiveToughness() - BlockKeywordForecast.FlankingLoss(attacker, block.Blocker)
                : changes.GetValueOrDefault(block.Blocker).Left(block.Blocker, block.Blocker.GetEffectiveToughness()));
        }

        var damage = AttackerPumpForecast.UnblockedDamage(attacker, boosted);
        if (blockers < CombatDeclarationRules.MinBlockers(attacker)) return Reaches(damage);
        if (!CombatAbilities.HasTrample(attacker)) return 0;
        var increase = changes is null ? BlockKeywordForecast.RampageBonus(attacker, blockers)
            : changes.GetValueOrDefault(attacker).DamageOf(attacker);
        var acrossStrikes = (long)increase * (CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1);
        return Reaches((int)Math.Clamp(damage + acrossStrikes - soaked, 0, int.MaxValue));

        // A shield reads each hit of double strike by itself (CR 510.4).
        int Reaches(int dealt)
        {
            if (defender is null || !StandingDamageForecast.Active(defender)) return dealt;
            var last = CombatAbilities.HasDoubleStrike(attacker) ? Math.Min(dealt, damage - damage / 2) : dealt;
            return StandingDamageForecast.Combat(attacker, null, defender, last)
                + StandingDamageForecast.Combat(attacker, null, defender, dealt - last);
        }
    }

    /// <summary>The life and poison counters <paramref name="attackers"/>
    /// cost the player they get through <paramref name="blocks"/> to.</summary>
    public static OpponentThreat.Harm Taken(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<BlockerDeclaration> blocks,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null, Player? defender = null)
    {
        var total = new OpponentThreat.Harm();
        foreach (var attacker in attackers)
        {
            var damage = Through(attacker, blocks, boosted, defender);
            total += OpponentThreat.HarmOf(attacker, damage);
            if (defender is not null) total += new OpponentThreat.Harm(RingChoices.OpenHitLifeLoss(attacker, defender, damage), 0);
        }
        return total;
    }

    /// <summary>Whether this combat damage on top of
    /// <paramref name="alreadyTaken"/> kills <paramref name="player"/>
    /// (CR 704.5a, 704.5c, 704.6c).</summary>
    public static bool Kills(
        Player player, IReadOnlyList<Permanent> attackers, IReadOnlyList<BlockerDeclaration> blocks,
        OpponentThreat.Harm alreadyTaken = default,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null)
    {
        if (CombatHitBlockValue.CanPoison(player) || attackers.Count > 0 && attackers[0].Controller?.Ring is { TemptCount: >= 4 })
            return KillsWithSharedBlocks(player, attackers, new BlockPlan(blocks), boosted, alreadyTaken: alreadyTaken);
        var harm = alreadyTaken;
        for (var i = 0; i < attackers.Count; i++)
        {
            var attacker = attackers[i];
            var through = Through(attacker, blocks, boosted, player);
            if (OpponentThreat.CommanderKills(player, attacker, through)) return true;
            harm += OpponentThreat.HarmOf(attacker, through);
        }
        return harm.Kills(player);
    }

    public static bool KillsWithSharedBlocks(Player player, IReadOnlyList<Permanent> attackers, BlockPlan plan,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null,
        StaticCombatPolicy.Projection? combat = null, OpponentThreat.Harm alreadyTaken = default)
    {
        var harm = alreadyTaken;
        var through = new Dictionary<Permanent, int>();
        // Each first-strike or regular hit applies its own toxic counters (CR 702.164c).
        var watched = CombatHitBlockValue.CanPoison(player) || attackers.Count > 0 && attackers[0].Controller?.Ring is { TemptCount: >= 4 };
        BlockCombatEval.ProjectDamage(plan, attackers, recordThrough: watched ? null : Record,
            boosted: boosted, combat: combat?.WithBlocks(plan), defendingPlayer: player,
            recordDamage: watched ? Arrived : null, includeSpendable: watched);

        void Arrived(Permanent attacker, object recipient, int damage)
        {
            if (recipient is Player) harm += new OpponentThreat.Harm(RingChoices.HitLifeLoss(attacker, player, damage), 0);
            if (recipient != player) return;
            Record(attacker, damage);
            harm += new OpponentThreat.Harm(0, CombatHitBlockValue.For(player, attacker, damage).Poison);
        }

        void Record(Permanent attacker, int damage)
        {
            harm += OpponentThreat.HarmOf(attacker, damage, singleHit: true);
            through[attacker] = through.GetValueOrDefault(attacker) + damage;
        }

        return harm.Kills(player) || through.Any(hit => OpponentThreat.CommanderKills(player, hit.Key, hit.Value));
    }

    /// <summary>
    /// <paramref name="blocks"/>, with creatures from <paramref name="spare"/>
    /// put in front of attackers while the damage still coming would kill
    /// <paramref name="player"/>. Where that is not enough, the blockers of
    /// <paramref name="blocks"/> are assigned again with the rest. Unchanged
    /// when they survive as it is, and when no block saves them (no creature is
    /// thrown away for nothing).
    /// </summary>
    public static IReadOnlyList<BlockerDeclaration> Complete(
        Player player, IReadOnlyList<Permanent> attackers, IReadOnlyList<BlockerDeclaration> blocks,
        IReadOnlyList<Permanent> spare, BlockLegalityMemo? memo, OpponentThreat.Harm alreadyTaken = default,
        Dictionary<Permanent, int>? capacity = null,
        IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted = null)
    {
        if (!Kills(player, attackers, blocks, alreadyTaken, boosted)) return blocks;

        memo ??= new();
        return Saving(player, attackers, blocks, spare, memo, alreadyTaken, capacity, boosted)
            ?? Saving(player, attackers, [], blocks.Select(b => b.Blocker).Concat(spare).Distinct(), memo, alreadyTaken, capacity, boosted)
            ?? blocks;
    }

    /// <summary><paramref name="blocks"/> with enough of
    /// <paramref name="spare"/> added to keep <paramref name="player"/> alive,
    /// or null when that cannot be done.</summary>
    private static IReadOnlyList<BlockerDeclaration>? Saving(
        Player player, IReadOnlyList<Permanent> attackers, IReadOnlyList<BlockerDeclaration> blocks,
        IEnumerable<Permanent> spare, BlockLegalityMemo memo, OpponentThreat.Harm alreadyTaken,
        Dictionary<Permanent, int>? capacity, IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted)
    {
        var completed = blocks.ToList();
        var left = spare
            .OrderBy(c => Evaluation.PermanentWorth.CombatLoss(c, scale: 1))
            .ToList();
        var remaining = capacity is null ? null : new Dictionary<Permanent, int>(capacity);
        if (remaining is not null)
        {
            foreach (var block in blocks)
                remaining[block.Blocker] = remaining.GetValueOrDefault(block.Blocker, 1) - 1;
        }
        var open = attackers.ToList();
        while (open.Count > 0)
        {
            // The attacker to stop first: a lethal commander, then, while the
            // poison coming is lethal, the most counters, then the most damage.
            var harm = alreadyTaken + Taken(attackers, completed, boosted, player);
            if (CombatHitBlockValue.CanPoison(player))
            {
                CombatSearch.WatchedBlockCost(player, attackers, new BlockPlan(completed), out _, out var watched, out var dealt,
                    boosted: boosted);
                harm = new(harm.Life, alreadyTaken.Poison + watched + dealt);
            }
            var poisoned = harm.PoisonsOut(player);
            var attacker = open
                .OrderByDescending(a => OpponentThreat.CommanderKills(player, a, Through(a, completed, boosted, player)))
                .ThenByDescending(a => poisoned
                    ? OpponentThreat.HarmOf(a, Through(a, completed, boosted, player)).Poison
                        + CombatHitBlockValue.For(player, a, Through(a, completed, boosted, player)).Poison : 0)
                .ThenByDescending(a => Through(a, completed, boosted, player))
                .First();
            open.Remove(attacker);
            if (Through(attacker, completed, boosted, player) == 0) continue;
            if (!TryBlock(attacker, completed, left, memo, remaining, player)) continue;
            if (!Kills(player, attackers, completed, alreadyTaken, boosted)) return completed;
        }

        return null;
    }

    /// <summary>Moves creatures from <paramref name="left"/> into
    /// <paramref name="blocks"/> in front of <paramref name="attacker"/>: as
    /// many as it takes to block it (CR 509.1b), or one more when it is
    /// already blocked. False, with nothing moved, when there are too few.</summary>
    public static bool TryBlock(
        Permanent attacker, List<BlockerDeclaration> blocks, List<Permanent> left, BlockLegalityMemo memo,
        Dictionary<Permanent, int>? remaining = null, Player? defender = null)
    {
        var already = blocks.Count(b => ReferenceEquals(b.Attacker, attacker));
        var needed = Math.Max(1, CombatDeclarationRules.MinBlockers(attacker) - already);
        if (CombatDeclarationRules.MaxBlockers(attacker) is { } maximum && already + needed > maximum) return false;
        var chosen = left.Where(b => memo.CanBlock(b, attacker)
            && (defender is null || !DamageEventCombatRisk.BlockLoses(defender, b, attacker)
                && !DepartureWatchValue.BlockLoses(defender, b, attacker)
                && !BlockChangeValue.BlockLoses(defender, b, attacker))
            && (remaining is null || already == 0 || !blocks.Contains(new BlockerDeclaration(b, attacker))))
            .Take(needed).ToList();
        if (chosen.Count < needed) return false;
        foreach (var blocker in chosen)
        {
            blocks.Add(new BlockerDeclaration(blocker, attacker));
            if (remaining is null || (remaining[blocker] = remaining.GetValueOrDefault(blocker, 1) - 1) == 0)
                left.Remove(blocker);
        }
        return true;
    }
}
