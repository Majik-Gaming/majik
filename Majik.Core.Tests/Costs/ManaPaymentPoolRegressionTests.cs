using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class ManaPaymentPoolRegressionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Abzan Devotee", "{U}{B}{R}", 10, true, 128)]
    [InlineData("Prismite", "{U}{B}{R}", 10, true, 64)]
    [InlineData("Ashnod's Altar", "{B}{B}{B}{R}", 10, false, 32)]
    [InlineData("Supportive Parents", "{U}{B}{R}", 10, true, 128)]
    [InlineData("Abzan Devotee", "{U}{B}{R}", 3, true, 128)]
    [InlineData("Prismite", "{U}{B}{R}", 3, true, 64)]
    [InlineData("Ashnod's Altar", "{B}{B}{B}{R}", 3, false, 32)]
    [InlineData("Supportive Parents", "{U}{B}{R}", 3, true, 128)]
    public void ManaFiltersAndObjectCostsStayBoundedBesideGrantedTaps(
        string permanent, string symbols, int creatures, bool payable, int maxStates)
    {
        const int cap = 1_500;
        using var game = new TestGame(orderedManaSearchStateLimit: cap);
        foreach (var name in new[] { permanent, "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns" })
            ((Permanent)game.Place(game.Alice, name)).ClearSummoningSickness();
        game.Place(game.Bob, "Island");
        for (var i = 0; i < creatures; i++)
            game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();

        var cost = ManaCost.Parse(symbols + (payable ? new string('G', creatures) : ""));
        var search = PaymentContext.For(game.Alice).Search;
        var options = Payment.ManaSources(game.Alice)
            .Select(card => search.ManualAbilities(game.Alice, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var actual = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);
        var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
        output.WriteLine($"{permanent}, {cost}: {actual is not null}, {states} ordered states");
        Assert.InRange(states, 0, maxStates);
        Assert.Equal(payable, actual is not null);
        if (actual is not null)
            Assert.True(Payment.PoolAfter(game.Alice, actual)?.CanPay(cost));

        // On the full repeatable-filter board the comparison itself exhausts
        // its work budget. Compare every activation order on the smaller board.
        if (creatures == 10 && permanent == "Prismite") return;

        List<IManaAbility>? expected;
        ManaPaymentResolver.OrderedSearchStop stop;
        // Keep the established grouping of interchangeable creatures on the
        // larger boards. On the smaller boards also try each creature separately.
        using (ManaPaymentResolver.WithoutOutputBound())
        using (ManaPaymentResolver.WithoutPlainPhase())
        using (creatures == 3 ? ManaPaymentResolver.WithoutGrouping() : null)
            expected = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false,
                out stop, anyWitness: true, namedSources: true);
        Assert.Null(stop.Reason);
        Assert.Equal(expected is not null, actual is not null);
    }

    [Theory]
    [InlineData("Cryptolith Rite")]
    [InlineData("Elven Chorus")]
    public void TwoTapGrantsWithManyColorChoicesCanPayThirteenMana(string granter)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 1_500);
        game.Place(game.Bob, "Island");
        var cost = ManaCost.Parse("{U}{B}{R}" + new string('G', 10));
        var options = Options(game, [granter, "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns"],
            creatures: 10, cost);
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null,
            everySource: false, out var stop);
        var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
        output.WriteLine($"{granter}: {states} ordered states");
        Assert.Null(stop.Reason);
        Assert.InRange(states, 0, 128);
        Assert.NotNull(plan);
        Assert.True(Payment.PoolAfter(game.Alice, plan)?.CanPay(cost));
    }

    // CR 601.2g, 605.3a. A bound that is too low would hide each of these.
    [Theory]
    // The price of {G/W} is paid with white, so the filter adds two green.
    [InlineData("{1}{G}{G}", "Wooded Bastion", "Plains", "Eldrazi Temple")]
    // The Attendant taps for the mana that then pays for its sacrifice.
    [InlineData("{W}{U}{B}{G}", "Dromar's Attendant", "Citanul Hierophants")]
    // The two creatures are sacrificed one after the other.
    [InlineData("{1}{B}{R}", "Prismite", "Skirk Prospector", "Phyrexian Altar", "Wastes")]
    // Seton taps itself and another Druid for its own ability.
    [InlineData("{G}{G}", "Bog Initiate", "Seton, Krosan Protector", "Heritage Druid")]
    public void ABoundDoesNotHideAPayment(string symbols, params string[] names)
    {
        using var game = new TestGame();
        var options = Options(game, names, creatures: 0, ManaCost.Parse(symbols));

        var steps = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, ManaCost.Parse(symbols), null, everySource: false);

        Assert.NotNull(steps);
        Assert.True(Payment.PoolAfter(game.Alice, steps)?.CanPay(ManaCost.Parse(symbols)));
    }

    private static readonly string[] Filters =
        ["Prismite", "Skyshroud Elf", "Energy Refractor", "Salvaged Manaworker", "Wooded Bastion", "Graven Cairns", "Dromar's Attendant"];

    private static readonly string[] Others =
    [
        "Phyrexian Altar", "Ashnod's Altar", "Skirk Prospector", "Heritage Druid", "Seton, Krosan Protector",
        "Citanul Hierophants", "Dromar's Attendant", "Salvaged Manaworker", "Eldrazi Temple", "Plains", "Swamp", "Forest", "Wastes",
    ];

    private static readonly string[] Costs =
    [
        "{G}{G}", "{1}{G}{G}", "{W}{W}", "{2}{B}{B}", "{W}{U}{B}", "{W}{U}{B}{G}", "{4}", "{6}", "{B}{B}{B}{R}", "{C}{C}{G}",
        "{3}{W}{W}", "{2}{R}{R}{R}", "{2/W}{G}{G}", "{B/R}{B}{B}",
    ];

    // Seeded boards with repeatable filters, sacrifice outlets and taps paid as a cost:
    // the answer and the price are those of the ordered search without the bounds.
    [Fact]
    public void TheBoundsKeepTheAnswerAndThePriceOnSeededBoards()
    {
        var random = new System.Random(7497);
        var faults = new List<string>();
        var (paid, refused) = (0, 0);
        for (var board = 0; board < 250; board++)
        {
            string[] names = [Filters[random.Next(Filters.Length)], .. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Others[random.Next(Others.Length)])];
            var creatures = random.Next(3);
            var symbols = Costs[random.Next(Costs.Length)];
            var cost = ManaCost.Parse(symbols);
            using var game = new TestGame();
            var options = Options(game, names, creatures, cost);

            var actual = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);
            List<IManaAbility>? expected;
            ManaPaymentResolver.OrderedSearchStop stop;
            using (ManaPaymentResolver.WithoutOutputBound())
                expected = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false, out stop);

            if (stop.Reached && expected is null) continue;
            if (actual is null) refused++;
            else paid++;
            if (expected is null != actual is null || !stop.Reached && Price(expected) != Price(actual))
                faults.Add($"board {board}, {symbols}, {creatures} creatures, {string.Join(", ", names)}: {Price(expected)} without the bounds, {Price(actual)} with them");
        }

        output.WriteLine($"{paid} paid, {refused} refused");
        Assert.Empty(faults);
        Assert.InRange(paid, 40, 210);
        Assert.InRange(refused, 40, 210);

        // Fewest sources, then the fewest that cost more than a tap.
        static (int Steps, int Spending)? Price(List<IManaAbility>? steps) => steps is null ? null
            : (steps.Count, steps.Count(step => !step.TapsAsCost || !ManaPaymentResolver.IsFree(step)
                || ManaPaymentState.ReasonFor(step) != OrderedReason.None));
    }

    private static IReadOnlyList<IManaAbility>[] Options(TestGame game, IEnumerable<string> names, int creatures, ManaCost cost)
    {
        foreach (var name in names)
            ((Permanent)game.Place(game.Alice, name)).ClearSummoningSickness();
        for (var i = 0; i < creatures; i++)
            game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();
        var search = PaymentContext.For(game.Alice).Search;
        return Payment.ManaSources(game.Alice).Select(card => search.ManualAbilities(game.Alice, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
    }
}
