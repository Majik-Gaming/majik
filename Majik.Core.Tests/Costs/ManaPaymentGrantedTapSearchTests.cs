using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class ManaPaymentGrantedTapSearchTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("{17}{G}", true)]
    [InlineData("{20}{G}", false)]
    public void TheTurn39PositionStaysWithinTheSearchCap(string symbols, bool payable)
    {
        using var game = new TestGame(
            alice: new(Life: 3, Commanders: ["Omnath, Locus of Mana"]), bob: new(Commanders: ["Talrand, Sky Summoner"]),
            carol: new(Commanders: ["Isamaru, Hound of Konda"]), dave: new(Commanders: ["Krenko, Mob Boss"]),
            format: GameFormat.Commander, seed: 55433);
        var you = game.Alice;
        game.SetTurn(you, turn: 39);
        foreach (var name in new[]
        {
            "Forest", "Forest", "Forest", "Kraul Warrior", "Forest", "Fellwar Stone", "Meng Huo, Barbarian King",
            "Forest", "Forest", "Forest", "Mother Bear", "Flesh Burrower", "Whiptongue Hydra", "Overwhelming Instinct",
            "Citanul Hierophants", "Arcane Signet", "Forest", "Southern Elephant", "Sporecap Spider", "Forest",
        })
            ((Permanent)game.Place(you, name)).ClearSummoningSickness();
        game.Enter(you, "Undergrowth Leopard");
        game.Enter(you, "Lotus Cobra");
        game.Place(you, "Devkarin Dissident", ZoneType.Hand);
        game.Place(you, "Kenrith's Transformation", ZoneType.Hand);

        var opponent = game.Game.Players[3];
        for (var i = 0; i < 12; i++) game.Place(opponent, "Plains");
        game.Place(opponent, "Gavony Trapper");
        var grenadier = (Permanent)game.Place(opponent, "Alaborn Grenadier");
        game.Place(opponent, "Tundra Wall");
        ((Permanent)game.Place(opponent, "Lance")).AttachTo(grenadier);
        var shuttle = (Permanent)game.Place(opponent, "Shuttlecraft Galileo");
        CountersService.Add(shuttle, CounterType.Charge, 6);
        shuttle.Tap();
        game.Place(opponent, "Avacyn, Angel of Hope");

        var cost = ManaCost.Parse(symbols);
        var options = Options(game, cost);
        const int cap = 256;
        using var limit = ManaPaymentResolver.WithStateCap(cap);
        var plan = Search(game, options, cost);

        output.WriteLine($"{symbols}: {ManaPaymentResolver.LastSearchStates} states");
        ManaPaymentResolver.LastSearchStates.Should().BeLessThan(cap);
        (plan is not null).Should().Be(payable);

        var abilities = options.SelectMany(group => group).ToArray();
        var grants = abilities.Where(ability =>
            ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.From: ManaReadFrom.GrantedTap }).ToArray();
        var opening = ManaPaymentResolver.OpeningReads.Prove(abilities, new HashSet<ICard>(), you);
        grants.Should().NotBeEmpty().And.OnlyContain(ability => opening.Condition(ability) == true,
            "the opposing station symbol reads counters that this payment does not change");
    }

    [Fact]
    public void GrantedTapsOfDifferentCreaturesStaySmallBesideOrderedSources()
    {
        // Exercise the ordered grouping itself and leave the plain frontier,
        // measured below, out of the measurement.
        using var ordered = ManaPaymentResolver.WithoutPlainPhase();
        var cost = ManaCost.Parse("{W}{U}{B}{R}");
        const int cap = 3_000;
        using var limit = ManaPaymentResolver.WithStateCap(cap);
        int firstStates = 0;
        long previousBytes = 0;
        foreach (var count in new[] { 5, 10, 20, 40 })
        {
            using var game = new TestGame();
            Ready(game, "Citanul Hierophants");
            Ready(game, "Fellwar Stone");
            Ready(game, "Rakdos Signet");
            Ready(game, "Unknown Shores");
            game.Place(game.Bob, "Island");
            for (var i = 0; i < count; i++) Bearer(game, i);
            var options = Options(game, cost);
            options.Should().HaveCount(count + 4);
            var samples = AllocationMeasurement.MeasureBytes(() => Search(game, options, cost));
            var context = $"Ordered mana search with {count} bearers.";
            var bytes = count == 40
                ? samples.AtMost(previousBytes * 3 - 1, context)
                : samples.ForGrowthBaseline(context);
            var plan = Search(game, options, cost);
            var states = ManaPaymentResolver.LastSearchStates;
            output.WriteLine($"{count} bearers: {states} states, {bytes:N0} bytes");
            states.Should().BeLessThan(cap, $"the board has {count} creatures with the same tap");
            plan.Should().NotBeNull();
            if (count == 5) firstStates = states;
            // One more creature adds one more count, never twice the subsets.
            states.Should().BeLessThanOrEqualTo(firstStates * count / 5);
            if (previousBytes > 0) bytes.Should().BeLessThan(previousBytes * 3);
            previousBytes = bytes;
        }
    }

    [Theory]
    [InlineData("{U}{B}{R}", true)]
    [InlineData("{B}{B}{B}{R}", false)]
    public void APaymentBesideDifferentCreaturesTakesAFixedNumberOfOrderedStates(string symbols, bool payable)
    {
        // The cap also counts the plain phase, which grows with the creatures.
        using var limit = ManaPaymentResolver.WithStateCap(5_000);
        foreach (var count in new[] { 5, 10, 20, 40 })
        {
            using var game = new TestGame();
            Ready(game, "Citanul Hierophants");
            Ready(game, "Fellwar Stone");
            Ready(game, "Rakdos Signet");
            Ready(game, "Graven Cairns");
            game.Place(game.Bob, "Island");
            game.Place(game.Bob, "Shuttlecraft Galileo");
            for (var i = 0; i < count; i++) Bearer(game, i);
            // Every source is needed for the payable cost.
            var cost = ManaCost.Parse(symbols + (payable ? string.Concat(Enumerable.Repeat("{G}", count)) : ""));
            var before = ManaPaymentResolver.OrderedSearchStatesTotal;
            var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, Options(game, cost), cost, null, everySource: false);
            var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
            output.WriteLine($"{count} bearers, {cost}: {states} states");
            states.Should().BeLessThan(128);
            (plan is not null).Should().Be(payable);
        }
    }

    [Theory]
    [InlineData(18031)]
    [InlineData(18032)]
    [InlineData(18033)]
    [InlineData(18034)]
    public void GroupingAgreesWithAllActivationOrders(int seed)
    {
        const int cases = 512;
        var random = new System.Random(seed);
        var costs = new[] { "{2}", "{G}{G}", "{3}", "{1}{U}", "{2}{B}", "{R}{B}", "{1}{W}{U}",
            "{2}{R}{G}", "{3}{G}{G}", "{R}{R}{B}", "{G}{C}", "{U}{C}" }.Select(ManaCost.Parse).ToArray();
        var problems = new List<string>();
        var paid = 0;
        using var ordered = ManaPaymentResolver.WithoutPlainPhase();
        using var memo = ManaPaymentResolver.WithSearchBudget(seed % 2 == 0 ? 1 : ManaPaymentResolver.EffectiveSearchBudget);
        for (var i = 0; i < cases; i++)
        {
            using var game = new TestGame(seed: seed + i);
            var you = game.Alice;
            Ready(game, "Citanul Hierophants");
            for (var j = random.Next(1, 4); j > 0; j--)
            {
                var bear = Bearer(game, j);
                if (random.Next(5) == 0) bear.Tap();
                if (random.Next(5) == 0) bear.HasSummoningSickness = true;
            }
            if (random.Next(2) == 0) Ready(game, "Rakdos Signet");
            if (random.Next(2) == 0) Ready(game, "Unknown Shores");
            if (random.Next(2) == 0)
            {
                Ready(game, "Fellwar Stone");
                game.Place(game.Bob, random.Next(2) == 0 ? "Plains" : "Island");
            }
            if (random.Next(3) == 0) game.AddMana(you, "G");
            var cost = costs[random.Next(costs.Length)];
            var options = Options(game, cost);
            var expected = Exhaustive(options, cost, you.ManaPool.Counts);
            var actual = Search(game, options, cost);
            if (expected) paid++;
            if (expected != (actual is not null))
                problems.Add($"seed {seed}, board {i}, cost {cost}: exhaustive {expected}, search {actual is not null}");
        }
        output.WriteLine($"{seed}: {paid} payable and {cases - paid} unpayable boards");
        paid.Should().BeInRange(1, cases - 1);
        problems.Should().BeEmpty();
    }

    // The generated boards have only taps and prices of one generic mana.
    // Enumerate every source, output and way to pay its price independently of
    // the planner's grouping, memoization, ranking and pruning.
    private static bool Exhaustive(IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaCost cost, ManaCounts opening)
    {
        var colors = new[] { ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless };
        var sources = options.Select(group => group.Select(ability => (Makes: ProjectedManaAbility.CountsOf(ability),
            Price: ability.ExtraCost?.Mana?.CheapestTotal ?? 0)).ToArray()).ToArray();
        sources.SelectMany(source => source).Should().OnlyContain(option => option.Price == 0 || option.Price == 1);
        return Pays(opening, 0);

        bool Pays(ManaCounts pool, int used)
        {
            if (pool.CanPay(cost)) return true;
            for (var i = 0; i < sources.Length; i++)
            {
                var bit = 1 << i;
                if ((used & bit) != 0) continue;
                foreach (var (makes, price) in sources[i])
                {
                    if (price == 0)
                    {
                        if (Pays(pool.Add(makes), used | bit)) return true;
                    }
                    else
                    {
                        foreach (var color in colors)
                            if (pool[color] != 0 && Pays(pool.Without(color, 1).Add(makes), used | bit)) return true;
                    }
                }
            }
            return false;
        }
    }

    /// <summary>The sources beside the granted taps: prices with and without a color, two
    /// filters that feed each other, two mana at once, snow mana, and equal outputs under different names.</summary>
    private static readonly string[] Beside =
    [
        "Rakdos Signet", "Dimir Signet", "Graven Cairns", "Sunken Ruins", "Unknown Shores", "Shimmering Grotto", "Fellwar Stone",
        "Sol Ring", "Mana Cylix", "Nantuko Elder", "Boreal Druid", "Snow-Covered Forest", "Swamp", "Llanowar Elves", "Elvish Mystic",
    ];

    private static readonly string[] Symbols =
    [
        "{2}", "{G}{G}", "{1}{U}", "{1}{W}{U}", "{R}{R}{B}", "{U/B}{G}{G}", "{2/W}{G}", "{S}{G}", "{S}{S}{1}", "{C}{C}{B}",
        "{B}{B}{B}{R}", "{W}{U}{B}{R}", "{G/U}{G/U}{R}", "{6}", "{2}{B}{B}{G}", "{4}{G}{G}{G}", "{1}{C}{U}", "{R}{R}{R}",
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TheShortestPaymentIsFound_BesideFiltersSnowAndHybridSymbols(int seed)
    {
        var random = new System.Random(seed * 7919);
        var problems = new List<string>();
        var paid = 0;
        const int cases = 200;
        for (var board = 0; board < cases; board++)
        {
            using var game = new TestGame(seed: board + 1);
            Ready(game, "Citanul Hierophants");
            for (var i = random.Next(0, 4); i > 0; i--) Bearer(game, i);
            var beside = Enumerable.Range(0, random.Next(1, 5)).Select(_ => Beside[random.Next(Beside.Length)]).ToArray();
            foreach (var name in beside) Ready(game, name);
            game.Place(game.Bob, random.Next(2) == 0 ? "Plains" : "Island");
            if (random.Next(4) == 0) game.AddMana(game.Alice, "{B}{R}");
            var cost = ManaCost.Parse(Symbols[random.Next(Symbols.Length)]);
            var options = Options(game, cost);
            var least = Shortest(options, cost, game.Alice.ManaPool.Units);
            if (least >= 0) paid++;
            var decidedFirst = Search(game, options, cost)?.Count ?? -1;
            int inOrder;
            using (ManaPaymentResolver.WithoutPlainPhase()) inOrder = Search(game, options, cost)?.Count ?? -1;
            if (decidedFirst != least || inOrder != least)
                problems.Add($"board {board} ({string.Join(", ", beside)}), cost {cost}: shortest {least}, found {decidedFirst} and {inOrder}");
        }
        paid.Should().BeInRange(1, cases - 1);
        problems.Should().BeEmpty();
    }

    // The fewest activations that pay, over every order, output and set of units
    // a price can take; -1 when none does. Every source here taps.
    private static int Shortest(IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaCost cost, IEnumerable<ManaUnit> opening)
    {
        var steps = options.SelectMany((group, at) => group.Select(ability => (Bit: 1 << at, Ability: ability))).ToArray();
        steps.Should().OnlyContain(step => step.Ability.TapsAsCost);
        var seen = new HashSet<string>();
        var level = new List<(int Used, ManaUnit[] Units)> { (0, opening.ToArray()) };
        for (var count = 0; level.Count != 0; count++)
        {
            if (level.Exists(state => ManaPool.CountOf(state.Units).CanPay(cost))) return count;
            var next = new List<(int Used, ManaUnit[] Units)>();
            foreach (var (used, units) in level)
            foreach (var (bit, ability) in steps.Where(step => (used & step.Bit) == 0))
            {
                var made = ProjectedManaAbility.UnitsOf(ability);
                var price = ability.ExtraCost?.Mana;
                for (var spent = 0; spent < 1 << units.Length; spent++)
                {
                    if (System.Numerics.BitOperations.PopCount((uint)spent) != (price?.CheapestTotal ?? 0)) continue;
                    if (price is not null && !ManaPool.CountOf(units.Where((_, i) => (spent >> i & 1) != 0)).CanPay(price)) continue;
                    ManaUnit[] left = [.. units.Where((_, i) => (spent >> i & 1) == 0), .. made];
                    if (seen.Add($"{used | bit}:{string.Join(',', left.Select(unit => $"{unit.Color}{unit.Snow}").Order())}"))
                        next.Add((used | bit, left));
                }
            }
            level = next;
        }
        return -1;
    }

    private static Permanent Ready(TestGame game, string name)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        return source;
    }

    private static Creature Bearer(TestGame game, int index)
    {
        // No two alike in name or size: only what they tap for is the same.
        var bearer = game.Place(game.Alice, new Creature($"Bearer {index}", "{1}{G}", 1 + index, 2 + index % 3));
        bearer.ClearSummoningSickness();
        return bearer;
    }

    private static IReadOnlyList<IReadOnlyList<IManaAbility>> Options(TestGame game, ManaCost cost)
    {
        var payer = game.Alice;
        var search = PaymentContext.For(payer).Search;
        return Payment.ManaSources(payer).Select(card => search.ManualAbilities(payer, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
    }

    private static List<IManaAbility>? Search(TestGame game, IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaCost cost) =>
        ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, options, cost, null,
            everySource: false, required: -1, manual: false, keepLastLife: false, reservedLife: 0);
}
