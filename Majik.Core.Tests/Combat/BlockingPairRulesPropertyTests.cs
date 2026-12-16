using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using BlockerDeclaration = Majik.Core.Players.Agents.BlockerDeclaration;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// CR 509.1b-c against a brute-force reading, with random pair rules on both sides of a pair. The oracle below is written
/// from the rule's words ("can't be blocked by creatures with power 2 or less", "can't be blocked except by creatures with
/// flying", "can't block creatures with greater power") over plain facts about each creature, and shares nothing with the
/// engine's filters or its judge: a declaration is legal iff it breaks no pair rule, no menace or "can't block alone", and
/// obeys as many lure requirements as any declaration that breaks none could.
/// </summary>
public sealed class BlockingPairRulesPropertyTests
{
    private const int Boards = 300;

    private enum Reads { PowerAtMost, PowerAtLeast, Black, Flying, LessPowerThanIt, MorePowerThanIt, Wall, ArtifactOrWhite }

    private sealed record Facts(int Power, bool Black, bool Flying, bool Lure, bool Menace, bool CantBlockAlone,
        bool Wall = false, bool Artifact = false, bool White = false);

    /// <summary>One printed rule: whose it is, which side it restricts, whether it is "except", and what it reads.</summary>
    private sealed record Rule(int Owner, bool OnAttacker, bool Except, Reads Reads, int Value);

    private static ObjectFilter FilterOf(Rule rule) => rule.Reads switch
    {
        Reads.PowerAtMost => ObjectFilter.PowerAtMost(rule.Value),
        Reads.PowerAtLeast => ObjectFilter.PowerAtLeast(rule.Value),
        Reads.Black => ObjectFilter.Is(ManaColor.Black),
        Reads.Flying => ObjectFilter.HasKeyword("Flying"),
        Reads.LessPowerThanIt => ObjectFilter.PowerLessThanSource,
        Reads.MorePowerThanIt => ObjectFilter.PowerGreaterThanSource,
        Reads.Wall => ObjectFilter.Is(CardSubtype.Wall),
        _ => ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(ManaColor.White),
    };

    private static bool Matches(Rule rule, Facts other, Facts subject) => rule.Reads switch
    {
        Reads.PowerAtMost => other.Power <= rule.Value,
        Reads.PowerAtLeast => other.Power >= rule.Value,
        Reads.Black => other.Black,
        Reads.Flying => other.Flying,
        Reads.LessPowerThanIt => other.Power < subject.Power,
        Reads.MorePowerThanIt => other.Power > subject.Power,
        Reads.Wall => other.Wall,
        _ => other.Artifact || other.White,
    };

    private sealed record Board(
        TestGame Game, List<Permanent> Attackers, List<Permanent> Blockers, Dictionary<Permanent, Facts> Facts,
        List<(Rule Rule, Permanent Owner)> Rules, CombatRestriction? BlackCreaturesRestriction);

    private static Permanent Make(TestGame game, Player player, string name, Facts facts)
    {
        var mana = facts.Black ? facts.White ? "{B}{W}" : "{B}" : facts.White ? "{W}" : "{1}";
        var creature = new Creature(name, mana, facts.Power, 2, subtypes: facts.Wall ? [CardSubtype.Wall] : []);
        if (facts.Artifact) creature.AddCardType(CardType.Artifact);
        creature.SetOwner(player);
        creature.SetController(player);
        creature.ClearSummoningSickness();
        void Give(string keyword) => creature.AddAbility(new KeywordAbility(keyword, creature, player));
        if (facts.Flying) Give("Flying");
        if (facts.Lure) Give("MustBeBlockedByAllAble");
        if (facts.Menace) Give("Menace");
        if (facts.CantBlockAlone) Give("CantBlockAlone");
        game.Place(player, creature);
        return creature;
    }

    private static Board Deal(System.Random rng, int attackers, int blockers, CombatRestriction? group, int maxPairRules = int.MaxValue)
    {
        var game = new TestGame();
        var effects = game.Services.Effects;
        var facts = new Dictionary<Permanent, Facts>(ReferenceEqualityComparer.Instance);
        var attacking = Enumerable.Range(0, attackers).Select(i =>
        {
            var f = new Facts(rng.Next(0, 5), rng.Next(3) == 0, rng.Next(4) == 0, rng.Next(100) < 45, rng.Next(100) < 20, false);
            var c = Make(game, game.Alice, $"A{i}", f);
            facts[c] = f;
            return c;
        }).ToList();
        var blocking = Enumerable.Range(0, blockers).Select(i =>
        {
            var f = new Facts(rng.Next(0, 5), rng.Next(3) == 0, rng.Next(4) == 0, false, false, rng.Next(100) < 30,
                Wall: i % 3 == 0, Artifact: i % 2 == 0, White: i % 3 == 1);
            var c = Make(game, game.Bob, $"B{i}", f);
            facts[c] = f;
            return c;
        }).ToList();

        var rules = new List<(Rule, Permanent)>();
        foreach (var creature in attacking.Concat(blocking))
        {
            var onAttacker = attacking.Contains(creature);
            while (rules.Count < maxPairRules && rng.Next(100) < 55)
            {
                var reads = (Reads)rng.Next(onAttacker ? 8 : 6);
                var attached = reads is Reads.Wall or Reads.ArtifactOrWhite;
                var rule = new Rule(0, onAttacker, attached || onAttacker && rng.Next(3) == 0, reads, rng.Next(0, 5));
                // "Can't block creatures that ...": the blocker's rule has no "except" form printed in the pool.
                rules.Add((rule, creature));
                if (attached)
                {
                    // CR 303.4, 509.1b: these two exceptions are on the Aura and compare the host's blockers.
                    var aura = game.Place(game.Alice, new Enchantment("Aura", "{U}", subtypes: [CardSubtype.Aura]));
                    aura.AttachTo(creature);
                    RuleEffects.CantBeBlockedExceptBy(Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)), FilterOf(rule))
                        .Materialize(new FrameBuildContext(aura, 0, effects));
                }
                else if (onAttacker)
                    effects.Register(rule.Except
                        ? RuleEffects.CantBeBlockedExceptByThisTurn(creature, FilterOf(rule))
                        : RuleEffects.CantBeBlockedByThisTurn(creature, FilterOf(rule)));
                else
                    RuleEffects.CantBlockCreatures(Selector.Source, FilterOf(rule)).Materialize(new FrameBuildContext((Card)creature, 0, effects));
            }
        }
        if (group is { } restriction)
            RuleEffects.StaticCombatRestrictions(Selector.Permanents(ObjectFilter.Is(ManaColor.Black)), restriction)
                .Materialize(new FrameBuildContext((Permanent)game.Place(game.Alice, "Mountain"), 0, effects));
        return new Board(game, attacking, blocking, facts, rules, group);
    }

    // ---- the oracle: the printed words over plain facts -------------------

    private static bool PairAllowed(Board board, Permanent attacker, Permanent blocker)
    {
        var a = board.Facts[attacker];
        var b = board.Facts[blocker];
        if (a.Black && board.BlackCreaturesRestriction == CombatRestriction.CannotBeBlocked
            || b.Black && board.BlackCreaturesRestriction == CombatRestriction.CannotBlock) return false;
        if (a.Flying && !b.Flying) return false; // CR 702.9b: nothing here has reach
        foreach (var (rule, owner) in board.Rules)
        {
            var (subject, other, subjectFacts, otherFacts) = rule.OnAttacker
                ? (attacker, blocker, a, b)
                : (blocker, attacker, b, a);
            if (!ReferenceEquals(owner, subject)) continue;
            var matched = Matches(rule, otherFacts, subjectFacts);
            if (rule.Except ? !matched : matched) return false;
        }
        return true;
    }

    private static bool Legal(Board board, BlockPlan plan)
    {
        if (plan.Blockers.Any(d => !PairAllowed(board, d.Attacker, d.Blocker))) return false;
        foreach (var attacker in board.Attackers)
        {
            var count = plan.Blockers.Count(d => ReferenceEquals(d.Attacker, attacker));
            if (count > 0 && count < (board.Facts[attacker].Menace ? 2 : 1)) return false;
        }
        return plan.Blockers.Count != 1 || !board.Facts[plan.Blockers[0].Blocker].CantBlockAlone;
    }

    private static int Obeyed(Board board, BlockPlan plan) =>
        plan.Blockers.Count(d => board.Facts[d.Attacker].Lure);

    private static IEnumerable<BlockPlan> AllPlans(IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> blockers)
    {
        var choice = new int[blockers.Count]; // -1 = no block
        Array.Fill(choice, -1);
        while (true)
        {
            var declared = new List<BlockerDeclaration>();
            for (var i = 0; i < blockers.Count; i++)
                if (choice[i] >= 0) declared.Add(new BlockerDeclaration(blockers[i], attackers[choice[i]]));
            yield return new BlockPlan(declared);
            var j = 0;
            while (j < choice.Length && ++choice[j] >= attackers.Count) { choice[j] = -1; j++; }
            if (j == choice.Length) yield break;
        }
    }

    private static string Describe(BlockPlan plan) =>
        plan.Blockers.Count == 0 ? "no blocks" : string.Join(", ", plan.Blockers.Select(d => $"{d.Blocker.Name}->{d.Attacker.Name}"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeclarationIsLegalExactlyWhenNoPairRuleIsBrokenAndTheMostLuresAreObeyed(bool groupRules)
    {
        var rng = new System.Random(6138);
        var plans = 0;
        var refusedByAPairRule = 0;
        var boardsWithALureAndARule = 0;
        for (var n = 0; n < Boards; n++)
        {
            CombatRestriction? group = groupRules ? (n % 3) switch
            {
                0 => CombatRestriction.CannotBlock,
                1 => CombatRestriction.CannotBeBlocked,
                _ => null,
            } : null;
            using var board = new BoardScope(groupRules ? Deal(rng, rng.Next(5), rng.Next(5), group, group is null ? 4 : 3)
                : Deal(rng, rng.Next(1, 4), rng.Next(1, 6), null));
            var b = board.Value;
            var effects = b.Game.Services.Effects;
            var taxes = b.Blockers.SelectMany(blocker => b.Attackers.Select(attacker => (blocker, attacker)))
                .Where(_ => groupRules && rng.Next(4) == 0).ToHashSet();
            bool Taxed(Permanent blocker, Permanent attacker) => taxes.Contains((blocker, attacker));

            // The offer: every pair the oracle allows is offered, and every pair it forbids is not.
            var offered = CombatDeclarationRules.LegalBlocks(b.Attackers, b.Blockers, effects);
            foreach (var attacker in b.Attackers)
                foreach (var blocker in b.Blockers)
                {
                    var expected = PairAllowed(b, attacker, blocker);
                    var offeredPair = offered.TryGetValue(blocker, out var list) && list.Contains(attacker);
                    offeredPair.Should().Be(expected, $"board {n}: {blocker.Name} blocking {attacker.Name}");
                    BlockLegality.CanBlock(blocker, attacker, out _, effects).Should().Be(expected, $"board {n}: the judge, {blocker.Name} blocking {attacker.Name}");
                }

            var all = AllPlans(b.Attackers, b.Blockers).ToList();
            var max = all.Where(p => Legal(b, p) && !p.Blockers.Any(d => Taxed(d.Blocker, d.Attacker))).Max(p => Obeyed(b, p));
            if (max > 0 && b.Rules.Count > 0) boardsWithALureAndARule++;
            CombatDeclarationRules.MaxBlockRequirements(b.Attackers, b.Blockers, effects, Taxed)
                .Should().Be(max, $"board {n}: the most lure requirements a free legal declaration obeys");

            foreach (var plan in all)
            {
                var expected = Legal(b, plan) && Obeyed(b, plan) >= max;
                var reason = CombatDeclarationRules.ValidateBlocks(plan, b.Attackers, b.Blockers, effects, Taxed);
                (reason is null).Should().Be(expected, $"board {n}, {Describe(plan)}: {reason}");
                var repaired = CombatDeclarationRules.RepairBlocks(plan, b.Attackers, b.Blockers, effects, Taxed);
                CombatDeclarationRules.ValidateBlocks(repaired, b.Attackers, b.Blockers, effects, Taxed)
                    .Should().BeNull($"board {n}: the repair of {Describe(plan)} is {Describe(repaired)}");
                repaired.Blockers.Where(d => Taxed(d.Blocker, d.Attacker)).Should().BeSubsetOf(plan.Blockers);
                if (expected) repaired.Blockers.Should().BeEquivalentTo(plan.Blockers, "a legal declaration is kept as it is");
                plans++;
                if (plan.Blockers.Any(d => !PairAllowed(b, d.Attacker, d.Blocker))) refusedByAPairRule++;
            }
        }
        plans.Should().BeGreaterThan(groupRules ? 1_000 : 20_000);
        refusedByAPairRule.Should().BeGreaterThan(plans / 10, "the generator must produce declarations the pair rules refuse");
        if (!groupRules)
            boardsWithALureAndARule.Should().BeGreaterThan(Boards / 4, "the generator must produce boards with both a lure and a pair rule");
    }

    private sealed class BoardScope(Board value) : IDisposable
    {
        public Board Value { get; } = value;
        public void Dispose() => Value.Game.Dispose();
    }
}
