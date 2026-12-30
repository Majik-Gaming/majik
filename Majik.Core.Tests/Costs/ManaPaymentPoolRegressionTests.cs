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
}
