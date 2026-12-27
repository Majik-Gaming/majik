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
    public void EqualGrantedTapsStaySmallBesideOrderedSources()
    {
        // Exercise the ordered grouping itself and leave the separately
        // tested plain frontier out of the measurement.
        using var ordered = ManaPaymentResolver.WithoutPlainPhase();
        var cost = ManaCost.Parse("{W}{U}{B}{R}");
        const int cap = 3_000;
        using var limit = ManaPaymentResolver.WithStateCap(cap);
        int firstStates = 0;
        long firstBytes = 0;
        foreach (var count in new[] { 5, 10, 20, 40 })
        {
            using var game = new TestGame();
            Ready(game, "Citanul Hierophants");
            Ready(game, "Fellwar Stone");
            Ready(game, "Rakdos Signet");
            Ready(game, "Unknown Shores");
            game.Place(game.Bob, "Island");
            // The printed names differ. They make and give up the same things.
            for (var i = 0; i < count; i++) Bearer(game, i);
            var options = Options(game, cost);
            options.Should().HaveCount(count + 4);
            if (count == 5) Search(game, options, cost); // Warm the measured path.
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var plan = Search(game, options, cost);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
            var states = ManaPaymentResolver.LastSearchStates;
            output.WriteLine($"{count} bearers: {states} states, {bytes:N0} bytes");
            states.Should().BeLessThan(cap, $"the board has {count} interchangeable taps");
            plan.Should().NotBeNull();
            if (count == 5) (firstStates, firstBytes) = (states, bytes);
            states.Should().BeLessThanOrEqualTo(firstStates);
            bytes.Should().BeLessThan(firstBytes * 3);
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

    private static Permanent Ready(TestGame game, string name)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        return source;
    }

    private static Creature Bearer(TestGame game, int index)
    {
        var bearer = game.Place(game.Alice, new Creature($"Bearer {index}", "{1}{G}", 2, 2));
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
