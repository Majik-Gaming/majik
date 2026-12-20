using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Combat;

public sealed class BlockCapacityOracleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, false, false, false)]
    [InlineData(2, true, false, false)]
    [InlineData(2, true, true, true)]
    [InlineData(null, true, true, false)]
    [InlineData(null, false, true, true)]
    public void JudgeAndRepairMatchIndependentPairEnumeration(int? capacity, bool menace, bool alone, bool tax)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 3).Select(i => (Permanent)game.Place(game.Alice, new Creature($"A{i}", "{1}", 2, 2))).ToArray();
        var blockers = Enumerable.Range(0, 2).Select(i => (Permanent)game.Place(game.Bob, new Creature($"B{i}", "{1}", 2, 2))).ToArray();
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Wastes");
        var (lure, menaceAttacker) = (attackers[0], attackers[1]);
        var (guard, helper) = (blockers[0], blockers[1]);
        lure.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", lure, game.Alice));
        if (menace) menaceAttacker.AddAbility(new KeywordAbility("Menace", menaceAttacker, game.Alice));
        if (alone) guard.AddAbility(new KeywordAbility("CantBlockAlone", guard, game.Bob));
        var effects = game.Services.Effects;
        if (capacity is > 1) effects.Register(RuleEffects.AdditionalBlocksThisTurn(guard, capacity.Value - 1));
        if (capacity is null) effects.Register(RuleEffects.UnlimitedBlocksThisTurn(guard));
        effects.Register(RuleEffects.BlockEachAttackerThisTurn(guard));
        var costs = game.Services.AttackRestrictions;
        if (tax) costs.Register(new BlockCost((b, a) => Taxed(new BlockerDeclaration(b, a)) ? 1 : 0));
        var request = new BlockRequest(game.Bob, attackers, blockers, effects, costs);
        var pairs = blockers.SelectMany(b => attackers.Select(a => new BlockerDeclaration(b, a))).ToArray();
        var plans = Enumerable.Range(0, 1 << pairs.Length)
            .Select(mask => new BlockPlan(pairs.Where((_, bit) => (mask & (1 << bit)) != 0).ToArray())).ToArray();
        var max = plans.Where(p => RespectsRestrictions(p) && !p.Blockers.Any(Taxed)).Max(Obeys);
        request.RequirementsToObey.Should().Be(max);
        request.Check(request.Default).Should().BeNull();
        foreach (var plan in plans)
        {
            var legal = RespectsRestrictions(plan) && Obeys(plan) >= max;
            (request.Check(plan) is null).Should().Be(legal);
            var repaired = request.Repair(plan);
            RespectsRestrictions(repaired).Should().BeTrue();
            Obeys(repaired).Should().BeGreaterThanOrEqualTo(max);
            request.Check(repaired).Should().BeNull();
            if (legal) repaired.Blockers.Should().Equal(plan.Blockers);
        }

        bool Taxed(BlockerDeclaration d) => tax && ReferenceEquals(d.Blocker, helper) && ReferenceEquals(d.Attacker, menaceAttacker);
        int Obeys(BlockPlan p) => p.Blockers.Sum(d => (ReferenceEquals(d.Blocker, guard) ? 1 : 0) + (ReferenceEquals(d.Attacker, lure) ? 1 : 0));
        bool RespectsRestrictions(BlockPlan p)
        {
            var guards = p.Blockers.Count(d => ReferenceEquals(d.Blocker, guard));
            var helpers = p.Blockers.Count(d => ReferenceEquals(d.Blocker, helper));
            return guards <= (capacity ?? 3) && helpers <= 1 && (!alone || guards == 0 || helpers > 0)
                && (!menace || p.Blockers.Count(d => ReferenceEquals(d.Attacker, menaceAttacker)) != 1);
        }
    }

    /// <summary>Seeded boards of up to four a side against every assignment matrix, judged from the facts the board was
    /// built from: the restrictions, the most requirements a free declaration obeys, and what a choice costs.</summary>
    [Theory]
    [InlineData(3774, false, false)]
    [InlineData(6261, true, false)]
    [InlineData(62610, true, false)]
    [InlineData(6262, true, false)]
    [InlineData(6384, true, true)]
    public void JudgeDefaultAndRepairMatchEveryAssignmentOnSeededBoards(int seed, bool stacked, bool withCaps)
    {
        var random = new System.Random(seed);
        // CR 509.1c, 702.1 — with stacked, each attacker has up to three independent copies of the all-able
        // requirement, printed (an ability of its own) or granted, and each is one requirement for each able blocker.
        var copies = new System.Random(seed ^ 1);
        var plansChecked = 0;
        var stackedBoards = 0;
        for (var board = 0; board < 120; board++)
        {
            using var game = new TestGame();
            var attackers = new Permanent[random.Next(5)];
            var lured = new int[attackers.Length];
            var minimum = new int[attackers.Length];
            var maximum = new int[attackers.Length];
            var flies = new bool[attackers.Length];
            var effects = game.Services.Effects;
            for (var a = 0; a < attackers.Length; a++)
            {
                maximum[a] = withCaps ? random.Next(4) switch { 0 => 1, 1 => 2, _ => int.MaxValue } : int.MaxValue;
                if (maximum[a] == int.MaxValue)
                    attackers[a] = game.Place(game.Alice, new Creature($"A{a}", "{1}", 2, 2));
                else
                {
                    var definition = CardDefinition.Creature($"A{a}", "{1}", 2, 2)
                        .WithAbility(RuleEffects.StaticMaxBlockers(Selector.Source, maximum[a]));
                    attackers[a] = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
                }
                lured[a] = random.Next(3) > 0 ? stacked ? 1 + copies.Next(3) : 1 : 0;
                minimum[a] = random.Next(4) switch { 0 => 2, 1 => 3, _ => 1 };
                flies[a] = random.Next(4) == 0;
                for (var i = 0; i < lured[a]; i++)
                {
                    if (i > 0 && copies.Next(2) == 0) effects.Register(AbilityEffects.Grant(attackers[a], "MustBeBlockedByAllAble"));
                    else Mark(attackers[a], game.Alice, "MustBeBlockedByAllAble");
                }
                if (minimum[a] == 2) Mark(attackers[a], game.Alice, "Menace");
                if (minimum[a] == 3)
                    attackers[a].AddAbility(new KeywordAbility("CantBeBlockedExceptByMinBlockers", attackers[a], game.Alice, arg: 3));
                if (flies[a]) Mark(attackers[a], game.Alice, "Flying");
            }

            if (lured.Any(n => n > 1)) stackedBoards++;
            for (var a = 0; a < attackers.Length; a++)
                effects.CountKeywordInstances(attackers[a], "MustBeBlockedByAllAble").Should().Be(lured[a], $"board {board}");
            var blockers = new Permanent[random.Next(5)];
            var alone = new bool[blockers.Length];
            var reaches = new bool[blockers.Length];
            var capacity = new int[blockers.Length];
            var each = new int[blockers.Length];
            var toll = new bool[blockers.Length];
            var taxed = new bool[blockers.Length, attackers.Length];
            for (var b = 0; b < blockers.Length; b++)
            {
                alone[b] = random.Next(3) == 0;
                blockers[b] = alone[b]
                    ? (Permanent)game.Place(game.Bob, b % 2 == 0 ? "Craven Hulk" : "Bonded Horncrest")
                    : game.Place(game.Bob, new Creature($"B{b}", "{1}", 2, 2));
                reaches[b] = random.Next(3) == 0;
                capacity[b] = random.Next(5) switch { 0 => 2, 1 => int.MaxValue, _ => 1 };
                each[b] = random.Next(5) switch { 0 => 1, 1 => 2, _ => 0 };
                toll[b] = random.Next(8) == 0;
                if (reaches[b]) Mark(blockers[b], game.Bob, "Reach");
                if (capacity[b] == 2) effects.Register(RuleEffects.AdditionalBlocksThisTurn(blockers[b], 1));
                if (capacity[b] == int.MaxValue) effects.Register(RuleEffects.UnlimitedBlocksThisTurn(blockers[b]));
                for (var i = 0; i < each[b]; i++) effects.Register(RuleEffects.BlockEachAttackerThisTurn(blockers[b]));
                for (var a = 0; a < attackers.Length; a++) taxed[b, a] = random.Next(5) == 0;
            }
            var lands = random.Next(4);
            for (var i = 0; i < lands; i++) game.Place(game.Bob, "Wastes");
            var costs = game.Services.AttackRestrictions;
            costs.Register(new BlockCost((b, a) => taxed[Array.IndexOf(blockers, b), Array.IndexOf(attackers, a)] ? 1 : 0));
            costs.Register(BlockCost.PerBlocker(b => toll[Array.IndexOf(blockers, b)] ? 1 : 0));

            var pairs = blockers.Length * attackers.Length;
            var request = new BlockRequest(game.Bob, attackers, blockers, effects, costs);
            var max = 0;
            for (var mask = 0; mask < 1 << pairs; mask++)
                if (Legal(mask) && Free(mask)) max = Math.Max(max, Obeys(mask));

            request.RequirementsToObey.Should().Be(max, $"board {board}");
            var standard = MaskOf(request.Default);
            (Legal(standard) && Free(standard) && Obeys(standard) == max).Should().BeTrue($"board {board}: the default");

            for (var mask = 0; mask < 1 << pairs; mask++)
            {
                var plan = PlanOf(mask);
                var legal = Legal(mask) && Obeys(mask) >= max && Cost(mask) <= lands;
                var reason = request.Check(plan);
                if (reason is null != legal) reason.Should().Be(legal ? null : "a reason", $"board {board}, mask {mask}");
                plansChecked++;
                if (mask % 97 != 0 && pairs > 8) continue;
                var repaired = MaskOf(request.Repair(plan));
                (Legal(repaired) && Obeys(repaired) >= max && Cost(repaired) <= lands).Should().BeTrue($"board {board}: repair of {mask}");
                if (legal) repaired.Should().Be(mask, $"board {board}: a legal declaration is kept");
            }

            if (pairs > 0)
                request.Check(new BlockPlan([new(blockers[0], attackers[0]), new(blockers[0], attackers[0])])).Should().NotBeNull();

            BlockPlan PlanOf(int mask) => new(Enumerable.Range(0, pairs).Where(i => (mask & (1 << i)) != 0)
                .Select(i => new BlockerDeclaration(blockers[i / attackers.Length], attackers[i % attackers.Length])).ToArray());
            int MaskOf(BlockPlan plan) => plan.Blockers.Sum(d =>
                1 << (Array.IndexOf(blockers, d.Blocker) * attackers.Length + Array.IndexOf(attackers, d.Attacker)));
            bool Has(int mask, int b, int a) => (mask & (1 << (b * attackers.Length + a))) != 0;
            bool Legal(int mask)
            {
                var blocking = 0;
                var lone = -1;
                for (var b = 0; b < blockers.Length; b++)
                {
                    var count = 0;
                    for (var a = 0; a < attackers.Length; a++)
                    {
                        if (!Has(mask, b, a)) continue;
                        if (flies[a] && !reaches[b]) return false;
                        count++;
                    }
                    if (count > capacity[b]) return false;
                    if (count > 0) (blocking, lone) = (blocking + 1, b);
                }
                for (var a = 0; a < attackers.Length; a++)
                {
                    var count = Enumerable.Range(0, blockers.Length).Count(b => Has(mask, b, a));
                    if (count > maximum[a] || count > 0 && count < minimum[a]) return false;
                }
                return blocking != 1 || !alone[lone];
            }
            int Obeys(int mask)
            {
                var total = 0;
                for (var b = 0; b < blockers.Length; b++)
                    for (var a = 0; a < attackers.Length; a++)
                        if (Has(mask, b, a)) total += each[b] + lured[a];
                return total;
            }
            int Cost(int mask)
            {
                var total = 0;
                for (var b = 0; b < blockers.Length; b++)
                {
                    var blocks = false;
                    for (var a = 0; a < attackers.Length; a++)
                    {
                        if (!Has(mask, b, a)) continue;
                        blocks = true;
                        if (taxed[b, a]) total++;
                    }
                    if (blocks && toll[b]) total++;
                }
                return total;
            }
            bool Free(int mask) => Cost(mask) == 0;
        }
        plansChecked.Should().BeGreaterThan(100_000);
        if (stacked) stackedBoards.Should().BeGreaterThan(30);
        output.WriteLine($"seed {seed}: {plansChecked} assignments, {stackedBoards} boards with stacked requirements");

        static void Mark(Permanent permanent, Majik.Core.Players.Player player, string keyword) =>
            permanent.AddAbility(new KeywordAbility(keyword, permanent, player));
    }

    [Fact]
    public void RepairDropsTheLastChargeAndKeepsEveryPairCoveredByTheFirstToll()
    {
        using var game = new TestGame();
        var a = game.Place(game.Alice, new Creature("A", "{1}", 2, 2));
        var b = game.Place(game.Alice, new Creature("B", "{1}", 2, 2));
        var guard = game.Place(game.Bob, new Creature("Guard", "{1}", 2, 2));
        var helper = game.Place(game.Bob, new Creature("Helper", "{1}", 2, 2));
        game.Place(game.Bob, "Wastes");
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.UnlimitedBlocksThisTurn(guard));
        var costs = game.Services.AttackRestrictions;
        costs.Register(BlockCost.PerBlocker(_ => 1));
        var request = new BlockRequest(game.Bob, [a, b], [guard, helper], effects, costs);
        var plan = new BlockPlan([new(guard, b), new(helper, b), new(guard, a)]);
        request.CostOf(plan)!.TotalValue.Should().Be(2);
        var repaired = request.Repair(plan);
        request.Check(repaired).Should().BeNull();
        repaired.Blockers.Should().Equal(plan.Blockers[0], plan.Blockers[2]);

        var extra = new BlockCost((_, target) => target == a ? 1 : 0);
        costs.Register(extra);
        request.CostOf(plan)!.TotalValue.Should().Be(3);
        request.Repair(plan).Blockers.Should().Equal(plan.Blockers[0]);
        costs.Unregister(extra);
        request.Check(repaired).Should().BeNull();
    }

    [Fact]
    public void AConditionalTollCanChangeWithoutReregisteringTheCost()
    {
        using var game = new TestGame();
        var a = game.Place(game.Alice, new Creature("A", "{1}", 2, 2));
        var guard = game.Place(game.Bob, new Creature("Guard", "{1}", 2, 2));
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.BlockEachAttackerThisTurn(guard));
        var toll = 0;
        var costs = game.Services.AttackRestrictions;
        costs.Register(BlockCost.PerBlocker(_ => toll));
        var request = new BlockRequest(game.Bob, [a], [guard], effects, costs);
        var original = request.Default;
        original.Blockers.Should().ContainSingle();
        toll = 1;
        request.RequirementsToObey.Should().Be(0);
        request.Check(request.Default).Should().BeNull();
        request.Repair(original).Blockers.Should().BeEmpty();
        toll = 0;
        request.RequirementsToObey.Should().Be(1);
    }

    [Fact]
    public async Task EachAttackerRequirementFollowsOnlyItsOwnIncarnationInAFork()
    {
        using var game = new TestGame();
        var a = game.Place(game.Alice, new Creature("A", "{1}", 2, 2));
        var b = game.Place(game.Alice, new Creature("B", "{1}", 2, 2));
        var guard = game.Place(game.Bob, new Creature("Guard", "{1}", 2, 2));
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.AdditionalBlocksThisTurn(guard, 1));
        effects.Register(RuleEffects.UnlimitedBlocksThisTurn(guard));
        effects.Register(RuleEffects.BlockEachAttackerThisTurn(guard));
        var parent = new BlockRequest(game.Bob, [a, b], [guard], effects);
        parent.Check(new BlockPlan([new(guard, a), new(guard, a)])).Should().Contain("more than once");
        var fork = GameStateCloner.Clone(game.Players);
        using (fork.Players[0].Game!.EnterScope())
        {
            var copy = (Permanent)fork.CardMap[guard.InstanceId];
            var child = new BlockRequest(fork.PlayerMap[game.Bob],
                [(Permanent)fork.CardMap[a.InstanceId], (Permanent)fork.CardMap[b.InstanceId]], [copy], fork.Effects);
            child.RequirementsToObey.Should().Be(2);
            child.Default.Blockers.Should().OnlyContain(pair => pair.Blocker == copy);
            fork.Effects!.ExpireEndOfTurn();
            child.RequirementsToObey.Should().Be(0);
        }
        parent.RequirementsToObey.Should().Be(2);
        game.Leave(guard, ZoneType.Exile);
        await game.Services.Zones.MoveCardAsync(guard, ZoneType.Exile, ZoneType.Battlefield,
            ResolutionContext.For(game.Bob, null, null, chosenTargets: null), game.Bob);
        new BlockRequest(game.Bob, [a, b], [guard], effects).RequirementsToObey.Should().Be(0);
    }

    [Theory]
    [InlineData(10, 10, 0, 3)]
    [InlineData(10, 10, 10, 3)]
    [InlineData(30, 30, 0)]
    [InlineData(100, 1, 0)]
    [InlineData(30, 30, 3)]
    [Trait("Category", "Benchmark")]
    public void MatchingWorkIsBoundedByLegalPairs(int attackerCount, int blockerCount, int menaceCount, int capacity = 1)
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, attackerCount)
            .Select(i => (Permanent)game.Place(game.Alice, new Creature($"A{i}", "{1}", 2, 2))).ToArray();
        var blockers = Enumerable.Range(0, blockerCount)
            .Select(i => (Permanent)game.Place(game.Bob, new Creature($"B{i}", "{1}", 2, 2))).ToArray();
        foreach (var a in attackers.Take(menaceCount == 0 || capacity > 1 ? attackerCount : 1))
            a.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", a, game.Alice));
        foreach (var a in attackers.Take(menaceCount))
            a.AddAbility(new KeywordAbility("Menace", a, game.Alice));
        var effects = game.Services.Effects;
        if (blockerCount == 1) effects.Register(RuleEffects.UnlimitedBlocksThisTurn(blockers[0]));
        if (capacity > 1)
            foreach (var blocker in blockers) effects.Register(RuleEffects.AdditionalBlocksThisTurn(blocker, capacity - 1));
        else if (menaceCount > 0)
        {
            effects.Register(RuleEffects.AdditionalBlocksThisTurn(blockers[0], 1));
            effects.Register(RuleEffects.BlockEachAttackerThisTurn(blockers[0]));
        }
        var work = new CombatDeclarationRules.BlockSearchWork();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var maximum = CombatDeclarationRules.CountedMaxBlockRequirements(attackers, blockers, work);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        maximum.Should().Be(blockerCount == 1 ? attackerCount : blockerCount * capacity + (menaceCount > 0 && capacity == 1 ? 2 : 0));
        var bound = 1 << Math.Min(menaceCount, 3);
        work.Matchings.Should().BeInRange(1, bound);
        work.Steps.Should().BeLessThan(1L * bound * attackerCount * blockerCount * (2 * blockerCount * capacity + 5));
        output.WriteLine($"{attackerCount} attackers, {blockerCount} blockers, {menaceCount} menace. " +
            $"Matchings {work.Matchings}, steps {work.Steps}, allocated bytes {bytes}");
    }

}
