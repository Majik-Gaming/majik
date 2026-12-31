using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class ManaPaymentSpeedTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(null, false, 0)]
    [InlineData("Racers' Scoreboard", true, 0)]
    [InlineData("Racers' Scoreboard", false, 0)]
    [InlineData("Racers' Scoreboard", true, 4)]
    [InlineData("Racers' Scoreboard", false, 4)]
    public void ThirteenManaFromTenCreaturesStaysBounded(string? name, bool own, int speed)
    {
        using var game = new TestGame(seed: 7497, orderedManaSearchStateLimit: 1_500);
        if (name is not null)
        {
            var controller = own ? game.Alice : game.Bob;
            Ready(game, controller, name);
            SpeedRules.Change(controller, speed);
        }
        foreach (var companion in new[] { "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns" })
            Ready(game, game.Alice, companion);
        game.Place(game.Bob, "Island");
        for (var i = 0; i < 10; i++)
            game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();
        var cost = ManaCost.Parse("{U}{B}{R}" + new string('G', 10));
        var options = Options(game, cost);
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var plan = Search(game, options, cost);
        var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
        output.WriteLine($"{name ?? "No max speed card"}, payer controls it {own}, speed {speed}: {states} states");
        Assert.InRange(states, 0, 128);
        Assert.NotNull(plan);
        Assert.True(Payment.PoolAfter(game.Alice, plan)?.CanPay(cost));

        if (name is null)
        {
            var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var bytes = AllocationMeasurement.MeasureBytes(() => Search(game, options, cost))
                .ForGrowthBaseline("Payment beside no max speed card");
            output.WriteLine($"No max speed card: {bytes} bytes");
            Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        }
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    public async Task RacewayPaysWithItsSecondManaOnlyAtMaxSpeed(bool own, int speed)
    {
        using var game = new TestGame();
        var controller = own ? game.Alice : game.Bob;
        var raceway = Ready(game, controller, "Muraganda Raceway");
        Ready(game, game.Alice, "Citanul Hierophants");
        Ready(game, game.Alice, "Grizzly Bears");
        Ready(game, game.Alice, "Forest");
        SpeedRules.Change(controller, speed);
        SpeedRules.Change(own ? game.Bob : game.Alice, 4);

        var cost = ManaCost.Parse("{C}{C}{G}");
        var plan = CompareWithAllOrders(game, cost);
        Assert.Equal(own && speed == 4, plan is not null);
        if (plan is null) return;
        Assert.Single(plan, step => ReferenceEquals(step.Source, raceway));
        await Produce(game, plan, cost);
        Assert.True(raceway.IsTapped);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    public async Task ScoreboardDiscountIsSetBeforePaying(bool own, int speed)
    {
        using var game = new TestGame();
        var controller = own ? game.Alice : game.Bob;
        Ready(game, controller, "Racers' Scoreboard");
        var forest = Ready(game, game.Alice, "Forest");
        var spell = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        SpeedRules.Change(controller, speed);
        SpeedRules.Change(own ? game.Bob : game.Alice, 4);

        var discounted = own && speed == 4;
        var cost = CostReduction.GetEffectiveCost(spell, game.Alice);
        Assert.Equal(discounted ? 0 : 1, cost.Generic);
        var plan = CompareWithAllOrders(game, cost);
        Assert.Equal(discounted, plan is not null);
        Assert.Equal(discounted, await game.CastAsync(game.Alice, spell));
        Assert.Equal(discounted, forest.IsTapped);
    }

    [Fact]
    public async Task TheSameMaxSpeedCreatureCanTapAndThenBeSacrificed()
    {
        using var game = new TestGame();
        var source = Ready(game, game.Alice, "Walking Sarcophagus");
        var granter = Ready(game, game.Alice, "Citanul Hierophants");
        Ready(game, game.Alice, "Phyrexian Altar");
        SpeedRules.Change(game.Alice, 4);
        // Leave just one creature available to tap. It can then be sacrificed
        // for blue, as can the already tapped Hierophants.
        granter.Tap();
        var cost = ManaCost.Parse("{G}{U}{U}");
        var plan = CompareWithAllOrders(game, cost);
        Assert.NotNull(plan);
        Assert.Same(source, plan[0].Source);
        await Produce(game, plan, cost);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    // CR 605.3b, 702.178a. The line is gone once the card is sacrificed, so it has to be tapped for its mana first.
    [Theory]
    [InlineData(true, 3, false)]
    [InlineData(true, 4, true)]
    [InlineData(false, 4, false)]
    public async Task AMaxSpeedManaLineIsUsedBeforeItsCreatureIsSacrificed(bool own, int speed, bool pays)
    {
        using var game = new TestGame();
        var controller = own ? game.Alice : game.Bob;
        var catalyzer = Ready(game, controller, "Endrider Catalyzer");
        Ready(game, game.Alice, "Phyrexian Altar");
        Ready(game, game.Alice, "Grizzly Bears");
        SpeedRules.Change(controller, speed);
        SpeedRules.Change(own ? game.Bob : game.Alice, 4);

        var cost = ManaCost.Parse("{U}{R}{R}{G}");
        var plan = CompareWithAllOrders(game, cost);
        Assert.Equal(pays, plan is not null);
        if (plan is null) return;
        Assert.Same(catalyzer, plan[0].Source);
        await Produce(game, plan, cost);
        Assert.Equal(ZoneType.Graveyard, catalyzer.Zone);
    }

    // CR 711.2b, 605.3b. What a level symbol gives the other Elves ends with the creature that has the symbol.
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public async Task ALevelSymbolsGrantIsUsedBeforeItsCreatureIsSacrificed(int level, bool pays)
    {
        using var game = new TestGame();
        var treespeaker = Ready(game, game.Alice, "Joraga Treespeaker");
        Ready(game, game.Alice, "Llanowar Elves");
        Ready(game, game.Alice, "Phyrexian Altar");
        CountersService.Add(treespeaker, CounterType.Level, level);

        var cost = ManaCost.Parse("{G}{G}{G}{G}{U}{U}");
        var plan = CompareWithAllOrders(game, cost);
        Assert.Equal(pays, plan is not null);
        if (plan is not null) await Produce(game, plan, cost);
    }

    // CR 717.2a. The level 2 section of this Class gives each Treasure a second mana ability.
    [Theory]
    [InlineData(1, 128)]
    [InlineData(2, 16)]
    [InlineData(3, 16)]
    public void AClassThatGrantsManaStaysBounded(int level, int most)
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 1_500);
        var talent = Ready(game, game.Alice, "Alchemist's Talent");
        for (var next = 2; next <= level; next++) Assert.True(talent.ClassState!.LevelUpTo(next));
        game.Services.Effects.BumpGeneration();
        for (var i = 0; i < 3; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        foreach (var companion in new[] { "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns" })
            Ready(game, game.Alice, companion);
        for (var i = 0; i < 10; i++)
            game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();

        var cost = ManaCost.Parse("{B}{B}{B}{R}");
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var plan = Search(game, Options(game, cost), cost);
        var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
        output.WriteLine($"Class level {level}: {states} states");
        Assert.InRange(states, 0, most);
        Assert.NotNull(plan);
        Assert.True(Payment.PoolAfter(game.Alice, plan)?.CanPay(cost));
    }

    [Fact]
    public void AGrantWithAnUndeclaredConditionHasOpaquePaymentInputs()
    {
        using var game = new TestGame();
        var source = Ready(game, game.Alice, "Grizzly Bears");
        var keyword = new KeywordAbility("Haste", source, game.Alice);
        var self = new ConditionalSelfGrant(keyword, card => !card.IsTapped, null, "conditional haste", "Haste");
        var group = AbilityEffects.PermanentsHave(source, ObjectFilter.YouControl, GrantedAbility.Keyword("Haste"),
            onlyWhile: _ => game.Alice.LifeTotal > 1);
        Assert.True(PaymentCharacteristicStability.HasOpaqueInputs(self.EffectOn(source)));
        Assert.True(PaymentCharacteristicStability.HasOpaqueInputs(group));
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static IReadOnlyList<IManaAbility>[] Options(TestGame game, ManaCost cost)
    {
        var search = PaymentContext.For(game.Alice).Search;
        return Payment.ManaSources(game.Alice).Select(card => search.ManualAbilities(game.Alice, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
    }

    private static List<IManaAbility>? Search(TestGame game, IReadOnlyList<IManaAbility>[] options, ManaCost cost) =>
        ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);

    private static List<IManaAbility>? CompareWithAllOrders(TestGame game, ManaCost cost)
    {
        var options = Options(game, cost);
        var actual = Search(game, options, cost);
        List<IManaAbility>? reference;
        ManaPaymentResolver.OrderedSearchStop stop;
        using (ManaPaymentResolver.WithoutOutputBound())
        using (ManaPaymentResolver.WithoutPlainPhase())
        using (ManaPaymentResolver.WithoutGrouping())
            reference = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null,
                everySource: false, out stop, anyWitness: true, namedSources: true);
        Assert.Null(stop.Reason);
        Assert.Equal(reference is not null, actual is not null);
        return actual;
    }

    private static async Task Produce(TestGame game, List<IManaAbility> plan, ManaCost cost)
    {
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        foreach (var step in plan)
            Assert.NotNull(await resolver.TryProduceAsync(step, game.Alice, null, default, () => { }));
        Assert.True(game.Alice.ManaPool.CanPay(cost));
    }
}
