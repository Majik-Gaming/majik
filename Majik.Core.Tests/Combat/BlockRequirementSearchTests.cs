using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// #3774 — a declaration obeys the most requirements the restrictions allow (CR 509.1c), however many attackers need
/// several blockers. The search is exact: no attacker count, clock or greedy step ever settles for fewer.
/// </summary>
public sealed class BlockRequirementSearchTests(ITestOutputHelper output)
{
    private static Creature Make(TestGame game, Player player, string name, params (string Keyword, int? Arg)[] keywords)
    {
        var creature = new Creature(name, "{1}", 2, 2) { Owner = player, Controller = player };
        creature.ClearSummoningSickness();
        game.Place(player, creature);
        foreach (var (keyword, arg) in keywords)
            creature.AddAbility(arg is { } n
                ? new KeywordAbility(keyword, creature, player, arg: n)
                : new KeywordAbility(keyword, creature, player));
        return creature;
    }

    private static readonly (string, int?) Lure = ("MustBeBlockedByAllAble", null);
    private static readonly (string, int?) Menace = ("Menace", null);
    private static readonly (string, int?) ThreeOrMore = ("CantBeBlockedExceptByMinBlockers", 3);

    /// <summary>The planner's board on #6190: three lured attackers that need three blockers each, with the free blockers
    /// {0,1,2}, {0,3,4} and {1,5,6}, and eight lured menace attackers that only blockers 2 and 7 block for free. Every
    /// other pair costs {1} (CR 509.1d), so no more than the eight blockers with a free pair can be required. With
    /// <paramref name="flying"/> the menace attackers fly and only 2 and 7 have reach.</summary>
    private sealed class Counterexample : IDisposable
    {
        public TestGame Game { get; } = new();
        public Creature[] Attackers { get; } = new Creature[11];
        public Creature[] Blockers { get; } = new Creature[13];
        public List<Permanent> Offered { get; } = new();
        public List<Permanent> Declarable { get; } = new();
        private static readonly int[][] Free = [[0, 1, 2], [0, 3, 4], [1, 5, 6]];

        public Counterexample(int? shuffle = null, bool flying = false)
        {
            var random = shuffle is { } seed ? new System.Random(seed) : null;
            foreach (var i in Order(11, random))
            {
                var keywords = i < 3 ? new[] { Lure, ThreeOrMore } : flying ? [Lure, Menace, ("Flying", null)] : [Lure, Menace];
                Attackers[i] = Make(Game, Game.Alice, $"A{i}", keywords);
                Offered.Add(Attackers[i]);
            }
            foreach (var i in Order(13, random))
            {
                Blockers[i] = Make(Game, Game.Bob, $"B{i}", flying && i is 2 or 7 ? [("Reach", null)] : []);
                Declarable.Add(Blockers[i]);
            }
            Game.Services.AttackRestrictions.Register(new BlockCost((b, a) => IsFree((Creature)b, (Creature)a) ? 0 : 1));
        }

        public bool IsFree(Creature blocker, Creature attacker)
        {
            var a = Array.IndexOf(Attackers, attacker);
            var b = Array.IndexOf(Blockers, blocker);
            return a < 3 ? Free[a].Contains(b) : b is 2 or 7;
        }

        public BlockRequest Request() => new(Game.Bob, Offered, Declarable, Game.Services.Effects, Game.Services.AttackRestrictions);

        /// <summary>The eight free blocks the greedy search missed nothing by refusing: A1, A2 and A3.</summary>
        public BlockPlan Eight() => Plan((1, 0), (1, 3), (1, 4), (2, 1), (2, 5), (2, 6), (3, 2), (3, 7));

        /// <summary>A legal shape that obeys only three: A0 with its three blockers.</summary>
        public BlockPlan Three() => Plan((0, 0), (0, 1), (0, 2));

        public BlockPlan Plan(params (int Attacker, int Blocker)[] pairs) =>
            new(pairs.Select(p => new BlockerDeclaration(Blockers[p.Blocker], Attackers[p.Attacker])).ToArray());

        public void Dispose() => Game.Dispose();

        private static IEnumerable<int> Order(int count, System.Random? random)
        {
            var order = Enumerable.Range(0, count).ToArray();
            random?.Shuffle(order);
            return order;
        }
    }

    private static void Obeys(Counterexample board, BlockRequest request, BlockPlan plan, int requirements)
    {
        request.Check(plan).Should().BeNull();
        plan.Blockers.Should().HaveCount(requirements);
        plan.Blockers.Should().OnlyContain(d => board.IsFree((Creature)d.Blocker, (Creature)d.Attacker));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void TheMaximumIsEight_WhateverTheOrderOfTheBoard(int? shuffle, bool flying)
    {
        using var board = new Counterexample(shuffle, flying);
        var request = board.Request();

        request.RequirementsToObey.Should().Be(8);
        Obeys(board, request, request.Default, 8);
        request.Check(board.Eight()).Should().BeNull();
        request.Check(board.Three()).Should().Contain("3 of 8");
        request.Check(BlockPlan.None).Should().Contain("0 of 8");
        var repaired = request.Repair(board.Three());
        Obeys(board, request, repaired, 8);
        request.Repair(repaired).Blockers.Should().Equal(repaired.Blockers);
    }

    // #6261 — a second copy of the requirement makes one of the interchangeable menace attackers differ: it must be
    // the one that opens, wherever it stands among the eight (each of its two blocks now obeys two, CR 509.1c).
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(10)]
    public void ADoubledLureAmongInterchangeableAttackers_IsTheOneThatOpens(int doubled)
    {
        using var board = new Counterexample();
        var attacker = board.Attackers[doubled];
        attacker.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", attacker, board.Game.Alice));
        var request = board.Request();

        request.RequirementsToObey.Should().Be(10);
        request.Check(request.Default).Should().BeNull();
        request.Default.Blockers.Count(d => ReferenceEquals(d.Attacker, attacker)).Should().Be(2);
        // The same eight blocks with one of the other menace attackers opened.
        var other = doubled == 3 ? 4 : 3;
        var eight = board.Plan((1, 0), (1, 3), (1, 4), (2, 1), (2, 5), (2, 6), (other, 2), (other, 7));
        request.Check(eight).Should().Contain("8 of 10");
        var repaired = request.Repair(eight);
        request.Check(repaired).Should().BeNull();
        repaired.Blockers.Count(d => ReferenceEquals(d.Attacker, attacker)).Should().Be(2);
    }

    [Fact]
    public void ReadingTheMaximumAndDefaultAgain_AllocatesNothing_AlsoWithCostsToBlock()
    {
        using var board = new Counterexample();
        var request = board.Request();
        var first = request.Default;
        _ = request.RequirementsToObey;

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            _ = request.RequirementsToObey;
            _ = request.Default;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.Should().Be(0);
        request.Default.Should().BeSameAs(first);
    }

    [Fact]
    public void RepairKeepsAPaidPairOnlyWhenItWasVolunteeredAndCostsNoRequirement()
    {
        using var board = new Counterexample();
        board.Game.Place(board.Game.Bob, "Wastes");
        var request = board.Request();
        var withPaid = new BlockPlan([.. board.Eight().Blockers, .. board.Plan((0, 8)).Blockers]);

        request.Check(withPaid).Should().Contain("can't be blocked except by 3");
        // A0 needs two more blockers besides the paid one: it stays unblocked and the paid pair goes.
        Obeys(board, request, request.Repair(withPaid), 8);
    }

    private CombatDeclarationRules.BlockSearchWork Search(
        BlockRequest request, AttackRestrictionRegistry? costs, int maximum)
    {
        var work = new CombatDeclarationRules.BlockSearchWork();
        var board = new BlockBoard(request.Attackers, request.Eligible, request.Effects,
            costs is null ? null : costs.IsTaxed, work, request.Defender);
        board.Maximum.Should().Be(maximum);
        board.Check(board.Default).Should().BeNull();
        output.WriteLine($"{request.Attackers.Count}x{request.Eligible.Count} maximum {maximum}: matchings {work.Matchings}, "
            + $"steps {work.Steps}, augmentations {work.Augmentations}, candidates {work.Candidates}, "
            + $"peak pending {work.PeakPending}, peak arcs {work.PeakArcs}");
        return work;
    }

    /// <summary>The bound on #6190: the eight identical menace attackers count as one, so four attackers need several
    /// blockers and at most 2^5 - 1 matchings are solved, however the board is ordered.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void TheTwentyFourCreatureBoard_SolvesAtMostThirtyOneMatchings(int? shuffle, bool flying)
    {
        using var board = new Counterexample(shuffle, flying);

        var work = Search(board.Request(), board.Game.Services.AttackRestrictions, 8);

        work.Matchings.Should().BeInRange(2, 31);
        work.Augmentations.Should().BeLessThanOrEqualTo(8 * work.Matchings);
        work.Candidates.Should().BeInRange(1, work.Matchings);
    }

    /// <summary>With two menace attackers able to open at once the eight no longer stand for one another: the raw bound
    /// is 2^12 - 1 for the eleven attackers, and the answer is still exact.</summary>
    [Fact]
    public void WhenTheInterchangeableAttackersCanOpenTogether_EveryOneIsSearchedAndTheAnswerIsExact()
    {
        using var board = new Counterexample();
        var effects = board.Game.Services.Effects;
        effects.Register(RuleEffects.AdditionalBlocksThisTurn(board.Blockers[2], 1));
        effects.Register(RuleEffects.AdditionalBlocksThisTurn(board.Blockers[7], 1));

        // A1 and A2 take {0,3,4} and {1,5,6}; blockers 2 and 7 open two menace attackers each.
        var work = Search(board.Request(), board.Game.Services.AttackRestrictions, 10);

        work.Matchings.Should().BeInRange(2, 4095);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(24)]
    public void IdenticalMenaceLuresThatAllFitOneAttacker_AreOneMatching(int size)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, size).Select(i => (Permanent)Make(game, game.Alice, $"A{i}", Lure, Menace)).ToArray();
        var blockers = Enumerable.Range(0, size).Select(i => (Permanent)Make(game, game.Bob, $"B{i}")).ToArray();

        var work = Search(new BlockRequest(game.Bob, attackers, blockers, game.Services.Effects), null, size);

        work.Matchings.Should().Be(1);
        work.Augmentations.Should().BeLessThanOrEqualTo(size);
        work.Candidates.Should().Be(1);
    }

    // The desktop bot's greedy proposal can put one tough blocker on each menace attacker.
    // At most half those choices can survive repair, even though the relaxation keeps all of them.
    [Theory]
    [InlineData(15, 2)]
    [InlineData(16, 2)]
    [InlineData(16, 3)]
    public void RepairBoundsHowManySeparatePreferredAttackersCanBeBlocked(int size, int minimum)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, size)
            .Select(i => Make(game, game.Alice, $"A{i}", Lure, minimum == 2 ? Menace : ThreeOrMore)).ToArray();
        var blockers = Enumerable.Range(0, size).Select(i => Make(game, game.Bob, $"B{i}")).ToArray();
        var proposal = new BlockPlan(blockers.Select((b, i) => new BlockerDeclaration(b, attackers[i])).ToArray());
        var work = new CombatDeclarationRules.BlockSearchWork();
        var board = new BlockBoard(attackers, blockers, game.Services.Effects, null, work);
        board.Maximum.Should().Be(size);
        var before = work.Matchings;

        var repaired = board.Repair(proposal);

        board.Check(repaired).Should().BeNull();
        repaired.Blockers.Intersect(proposal.Blockers).Should().HaveCount(size / minimum);
        (work.Matchings - before).Should().BeLessThanOrEqualTo(4 * size);
    }

    [Fact]
    public void OneUnlimitedBlockerStillNeedsADifferentPartnerForEachMenaceLure()
    {
        using var game = new TestGame();
        const int Size = 16;
        var attackers = Enumerable.Range(0, Size).Select(i => Make(game, game.Alice, $"A{i}", Lure, Menace)).ToArray();
        var blockers = Enumerable.Range(0, 1 + Size / 2).Select(i => Make(game, game.Bob, $"B{i}")).ToArray();
        game.Services.Effects.Register(RuleEffects.UnlimitedBlocksThisTurn(blockers[0]));

        var work = Search(new BlockRequest(game.Bob, attackers, blockers, game.Services.Effects), null, Size);

        work.Matchings.Should().BeLessThanOrEqualTo(4 * Size);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public void ALoneRestrictedBlockerWithNoHelper_HasAMaximumOfZeroInAFewMatchings(bool menace, int matchings)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 12)
            .Select(i => (Permanent)Make(game, game.Alice, $"A{i}", menace ? [Lure, Menace] : [Lure])).ToArray();
        var guard = Make(game, game.Bob, "Guard", ("CantBlockAlone", null));
        game.Services.Effects.Register(RuleEffects.UnlimitedBlocksThisTurn(guard));

        var work = new CombatDeclarationRules.BlockSearchWork();
        new BlockBoard(attackers, [guard], game.Services.Effects, null, work, game.Bob).Maximum.Should().Be(0);

        work.Matchings.Should().BeLessThanOrEqualTo(matchings);
    }

    /// <summary>#6262 — the bound on thirty against thirty holds where the only creature that can obey can't block alone,
    /// and its company has to share a menace attacker that asks for nothing.</summary>
    [Theory]
    [InlineData(29, 20)]
    [InlineData(2, 20)]
    [InlineData(1, 0)]
    public void ThirtyAttackersAndARestrictedBlocker_FindItsCompanyInAFewMatchings(int helpers, int maximum)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 30).Select(i =>
            (Permanent)Make(game, game.Alice, $"A{i}", i < 20 ? [Lure, ("Flying", null)] : [Menace])).ToArray();
        var guard = (Permanent)game.Place(game.Bob, "Bonded Horncrest");
        guard.AddAbility(new KeywordAbility("CanBlockOnlyFlying", guard, game.Bob));
        guard.AddAbility(new KeywordAbility("Reach", guard, game.Bob));
        game.Services.Effects.Register(RuleEffects.UnlimitedBlocksThisTurn(guard));
        Permanent[] blockers = [guard, .. Enumerable.Range(0, helpers).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears"))];
        var request = new BlockRequest(game.Bob, attackers, blockers, game.Services.Effects);

        var work = Search(request, null, maximum);

        work.Matchings.Should().BeLessThanOrEqualTo(12);
        request.Default.Blockers.Count(d => d.Blocker == guard).Should().Be(maximum);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public void OpposingLures_ShareTheBlockersToTheBestOfThem(int capacity, int maximum)
    {
        using var game = new TestGame();
        var menace = Make(game, game.Alice, "Menace", Lure, Menace);
        var plain = Make(game, game.Alice, "Plain", Lure);
        var first = Make(game, game.Bob, "First");
        var second = Make(game, game.Bob, "Second");
        if (capacity > 1) game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(first, capacity - 1));
        var request = new BlockRequest(game.Bob, [menace, plain], [first, second], game.Services.Effects);

        request.RequirementsToObey.Should().Be(maximum);
        request.Check(request.Default).Should().BeNull();
        request.Check(new BlockPlan([new(first, menace)])).Should().Contain("2 or more");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InARealCombat_TheCommittedBlocksObeyEight_WhoeverDeclares(bool bot)
    {
        using var board = new Counterexample();
        var game = board.Game;
        var attacking = new ScriptedAgent();
        attacking.QueueAttackers(new CombatPlan(board.Attackers
            .Select(a => new Majik.Core.Players.Agents.AttackerDeclaration(a, game.Bob)).ToArray()));
        // A seat that answers with a declaration obeying three, or the bot with whatever it would block.
        var scripted = new ScriptedAgent();
        scripted.QueueBlockers(board.Three());
        IPlayerAgent defending = bot ? new HeuristicBotAgent() : scripted;
        var declared = game.Record<Majik.Core.Domain.DomainEvents.CreatureBlocksEvent>();

        await game.Services.Combat.RunCombatAsync(game.Alice, game.Bob, attacking, defending, board.Attackers,
            new GameContext(game.Alice, new[] { game.Alice, game.Bob }, game.Alice, 1, null, game.Services.Stack));

        declared.Should().HaveCount(8);
        declared.Should().OnlyContain(e => board.IsFree((Creature)e.Blocker, (Creature)e.BlockedAttacker));
    }

    [Fact]
    public void ACreatureThatCantBlockAlone_IsGivenACompanionThatObeysNothing()
    {
        using var game = new TestGame();
        var lured = Make(game, game.Alice, "Lured", Lure);
        var menace = Make(game, game.Alice, "Menace", Menace, ("Flying", null));
        var guard = Make(game, game.Bob, "Guard", ("CantBlockAlone", null));
        // Only fliers: the helpers can block the flying menace attacker alone, and it takes two of them.
        var first = Make(game, game.Bob, "First", ("Reach", null), ("CanBlockOnlyFlying", null));
        var second = Make(game, game.Bob, "Second", ("Reach", null), ("CanBlockOnlyFlying", null));
        var request = new BlockRequest(game.Bob, [lured, menace], [guard, first, second], game.Services.Effects);

        request.RequirementsToObey.Should().Be(1);
        request.Default.Blockers.Should().BeEquivalentTo(new BlockerDeclaration[]
        {
            new(guard, lured), new(first, menace), new(second, menace),
        });
        request.Check(BlockPlan.None).Should().Contain("0 of 1");
        request.Check(new BlockPlan([new(guard, lured)])).Should().Contain("can't block alone");
        request.Check(new BlockPlan([new(guard, lured), new(first, menace)])).Should().Contain("2 or more");
        request.Check(request.Repair(new BlockPlan([new(guard, lured)]))).Should().BeNull();
    }

    [Fact]
    public void ACompanionThatWouldCostSomething_IsNotRequired()
    {
        using var game = new TestGame();
        var lured = Make(game, game.Alice, "Lured", Lure);
        var other = Make(game, game.Alice, "Other");
        var guard = Make(game, game.Bob, "Guard", ("CantBlockAlone", null));
        var helper = Make(game, game.Bob, "Helper");
        game.Place(game.Bob, "Wastes");
        var costs = game.Services.AttackRestrictions;
        costs.Register(new BlockCost((b, _) => ReferenceEquals(b, helper) ? 1 : 0));
        var request = new BlockRequest(game.Bob, [lured, other], [guard, helper], game.Services.Effects, costs);

        request.RequirementsToObey.Should().Be(0);
        request.Default.Blockers.Should().BeEmpty();
        request.Check(BlockPlan.None).Should().BeNull();
        request.Check(new BlockPlan([new(guard, lured), new(helper, other)])).Should().BeNull();
        request.Repair(new BlockPlan([new(guard, lured)])).Blockers.Should().BeEmpty();
    }

    [Fact]
    public void ARestrictedCreatureWithNoCompanion_HasNoRequirement_HoweverManyItCouldBlock()
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 3).Select(i => (Permanent)Make(game, game.Alice, $"A{i}", Lure)).ToArray();
        var guard = Make(game, game.Bob, "Guard", ("CantBlockAlone", null));
        game.Services.Effects.Register(RuleEffects.UnlimitedBlocksThisTurn(guard));
        var request = new BlockRequest(game.Bob, attackers, [guard], game.Services.Effects);

        request.RequirementsToObey.Should().Be(0);
        request.Check(BlockPlan.None).Should().BeNull();
    }

    [Fact]
    public void APartialBlockOnAMenaceAttackerWithNoRequirement_IsDroppedNotCompleted()
    {
        using var game = new TestGame();
        var menace = Make(game, game.Alice, "Menace", Menace);
        var first = Make(game, game.Bob, "First");
        Make(game, game.Bob, "Second");
        var request = new BlockRequest(game.Bob, [menace], [.. game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>()],
            game.Services.Effects);

        request.Repair(new BlockPlan([new(first, menace)])).Blockers.Should().BeEmpty();
    }

    /// <summary>Each attacker needs its own three blockers, so the most requirements is three for each of the most
    /// attackers whose blockers are disjoint: a set packing, which no greedy order finds in general.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    public void OverlappingThreeBlockerAttackers_TheMaximumIsTheExactPacking(int seed)
    {
        // Seeded boards where a greedy choice of which attackers to open stops three or more requirements short.
        var random = new System.Random(seed);
        var attackerCount = 11 + random.Next(4);
        var blockerCount = 9 + random.Next(8);
        var sets = Enumerable.Range(0, attackerCount)
            .Select(_ => Enumerable.Range(0, blockerCount).OrderBy(_ => random.Next()).Take(3).ToHashSet()).ToArray();
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, attackerCount)
            .Select(i => (Permanent)Make(game, game.Alice, $"A{i}", Lure, ThreeOrMore)).ToArray();
        var blockers = Enumerable.Range(0, blockerCount).Select(i => (Permanent)Make(game, game.Bob, $"B{i}")).ToArray();
        var costs = game.Services.AttackRestrictions;
        costs.Register(new BlockCost((b, a) => sets[Array.IndexOf(attackers, a)].Contains(Array.IndexOf(blockers, b)) ? 0 : 1));
        var best = 0;
        for (var mask = 0; mask < 1 << attackerCount; mask++)
        {
            var used = new HashSet<int>();
            if (Enumerable.Range(0, attackerCount).Where(i => (mask & (1 << i)) != 0).All(i => sets[i].All(used.Add)))
                best = Math.Max(best, 3 * System.Numerics.BitOperations.PopCount((uint)mask));
        }
        var request = new BlockRequest(game.Bob, attackers, blockers, game.Services.Effects, costs);

        request.RequirementsToObey.Should().Be(best);
        request.Default.Blockers.Should().HaveCount(best);
        request.Check(request.Default).Should().BeNull();
    }

}
