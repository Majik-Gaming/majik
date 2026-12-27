using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class ManaPaymentChoosingCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Springleaf Drum")]
    [InlineData("Holdout Settlement")]
    [InlineData("Phyrexian Tower")]
    [InlineData("Phyrexian Altar")]
    [InlineData("Arena of Glory")]
    public void AChoosingSourceBesideDifferentGrantedTapsStaysWithinTheSearchCap(string source)
    {
        foreach (var count in new[] { 5, 10, 20, 40 })
        {
            // The pool scan uses ten creatures. Larger boards are allowed
            // linear growth as the search can use more members of a class.
            var cap = count <= 10 ? 1_500 : 4_000;
            using var limit = ManaPaymentResolver.WithOrderedSearchLimit(cap);
            using var game = Board(source, count);
            var payable = "{U}{B}{R}" + string.Concat(Enumerable.Repeat("{G}", count));
            Check(game, source, count, payable, true, cap);
            Check(game, source, count, "{" + (3 * count) + "}{W}", false, cap);
        }
    }

    [Theory]
    [InlineData("Urza, Lord High Artificer", "{U}{U}{U}{U}{U}{U}{U}{U}{U}{U}", "{U}{U}{W}")]
    [InlineData("Heritage Druid", "{G}{G}{G}{G}{G}{G}{G}{G}{G}", "{G}{G}{W}")]
    public void RepeatableTapCostsUseAGroupOfDistinctPermanents(string outlet, string payable, string unpayable)
    {
        using var game = new TestGame();
        Ready(game, outlet);
        for (var i = 0; i < 10; i++)
        {
            var creature = CreatureAt(game, i);
            creature.AddCardType(CardType.Artifact);
            creature.AddSubtype(CardSubtype.Elf);
        }
        const int cap = 1_500;
        using var limit = ManaPaymentResolver.WithOrderedSearchLimit(cap);
        Check(game, outlet, 10, payable, true, cap);
        Check(game, outlet, 10, unpayable, false, cap);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(15)]
    public void AnAltarConsumesAtMostOneCreaturePerMana(int count)
    {
        using var game = new TestGame();
        Ready(game, "Phyrexian Altar");
        for (var i = 0; i < count; i++) CreatureAt(game, i);
        using var limit = ManaPaymentResolver.WithOrderedSearchLimit(5_000);
        Check(game, "Phyrexian Altar", count, $"{{{count - 1}}}{{W}}", true, 5_000);
        Check(game, "Phyrexian Altar", count, $"{{{count}}}{{W}}", false, 5_000);
    }

    [Theory]
    [InlineData(18795)]
    [InlineData(18796)]
    [InlineData(18797)]
    [InlineData(18798)]
    public void GroupedChoicesAgreeWithSearchingEachCard(int seed)
    {
        const int cases = 512;
        var random = new System.Random(seed);
        string[] outlets = ["Phyrexian Altar", "Skirk Prospector", "Urza, Lord High Artificer",
            "Springleaf Drum", "Phyrexian Tower", "Heritage Druid"];
        string[] symbols = ["{B}{B}", "{G}{G}", "{G}{W}", "{2}", "{3}", "{2}{R}", "{1}{U}", "{S}{R}", "{G/U}{G}"];
        var paid = 0;
        var problems = new List<string>();
        for (var i = 0; i < cases; i++)
        {
            using var game = new TestGame(seed: seed + i);
            var source = outlets[i % outlets.Length];
            Ready(game, source);
            if (random.Next(2) == 0) Ready(game, "Citanul Hierophants");
            if (random.Next(3) == 0) Ready(game, "Rakdos Signet");
            var count = random.Next(1, 4);
            for (var j = 0; j < count; j++)
            {
                var creature = CreatureAt(game, j);
                if (random.Next(3) == 0) creature.AddSubtype(CardSubtype.Goblin);
                if (random.Next(3) == 0) creature.AddSubtype(CardSubtype.Elf);
                if (random.Next(3) == 0) creature.AddCardType(CardType.Artifact);
                if (random.Next(4) == 0) creature.Tap();
                if (random.Next(4) == 0) creature.HasSummoningSickness = true;
            }
            if (random.Next(4) == 0) game.AddMana(game.Alice, "{G}");
            var cost = ManaCost.Parse(symbols[random.Next(symbols.Length)]);
            var options = Options(game, cost);
            List<IManaAbility>? expected;
            using (ManaPaymentResolver.WithoutGrouping()) expected = Search(game, options, cost);
            var actual = Search(game, options, cost);
            if (expected is not null) paid++;
            if (expected?.Count != actual?.Count)
                problems.Add($"{seed}/{i}, {source}, {cost}: expected {expected?.Count}, found {actual?.Count}");
        }
        output.WriteLine($"{seed}: {paid} payable and {cases - paid} unpayable boards");
        paid.Should().BeInRange(1, cases - 1);
        problems.Should().BeEmpty();
    }

    [Fact]
    public void ACreatureCanTapFirstAndThenBeSacrificedInPreferenceOrder()
    {
        using var game = new TestGame();
        var outlet = Ready(game, "Phyrexian Altar");
        var first = CreatureAt(game, 0);
        var second = CreatureAt(game, 1);
        foreach (var creature in new[] { first, second })
            creature.AddAbility(new ManaAbility(creature, game.Alice, ManaCost.Parse("{G}")));

        var cost = ManaCost.Parse("{G}{G}{W}{W}");
        var options = Options(game, cost);
        List<IManaAbility>? expected;
        using (ManaPaymentResolver.WithoutGrouping()) expected = Search(game, options, cost);
        var actual = Search(game, options, cost);
        actual.Should().NotBeNull().And.HaveCount(4);
        actual!.Select(step => step.Source).Should().Equal(expected!.Select(step => step.Source));
        var sacrifices = actual.Where(step => ReferenceEquals(step.Source, outlet)).Cast<ProjectedManaAbility>().ToArray();
        sacrifices.SelectMany(step => step.CostObjects!).Should().Equal(
            expected!.Where(step => ReferenceEquals(step.Source, outlet)).Cast<ProjectedManaAbility>().SelectMany(step => step.CostObjects!));
        foreach (var sacrifice in sacrifices)
            actual.Take(actual.IndexOf(sacrifice)).Should().Contain(step => ReferenceEquals(step.Source, sacrifice.CostObjects!.Single()));
    }

    [Fact]
    public void TheSpellCanKeepItsOwnCreatureForAnAdditionalCost()
    {
        using var game = new TestGame();
        Ready(game, "Phyrexian Tower");
        var reserved = CreatureAt(game, 0);
        var other = CreatureAt(game, 1);
        var cost = ManaCost.Parse("{B}{B}");
        var spend = ManaSpendContext.None.Taking([reserved]);
        var plan = Search(game, Options(game, cost), cost, spend);
        plan.Should().ContainSingle().Which.Should().BeOfType<ProjectedManaAbility>()
            .Which.CostObjects.Should().Equal(other);
    }

    [Fact]
    public async Task ExhaustingTheSearchReportsTheBoardAndAllowsOnlyARemoteSeatToProceed()
    {
        using var game = Board("Phyrexian Tower", 3);
        using var faults = EngineDiagnostics.Collect();
        using var limit = ManaPaymentResolver.WithOrderedSearchLimit(0);
        var cost = ManaCost.Parse("{B}{B}");
        var context = PaymentContext.For(game.Alice);
        var mana = new ManaAvailability(context);
        mana.CanPayOrAnnounceManually(cost, ManaSpendContext.None).Should().BeFalse();
        faults.Faults.Should().ContainSingle().Which.Context.Should().Contain("Phyrexian Tower").And.Contain("{B}{B}");
        game.Services.Decisions.Seat(game.Alice, new Majik.Core.Decisions.AgentDecider(new Majik.Core.Players.Agents.ScriptedAgent()),
            Majik.Core.Decisions.SeatKind.Remote);
        mana.CanPayOrAnnounceManually(cost, ManaSpendContext.None).Should().BeTrue();

        var request = new PaymentRequest(TotalCost.OfMana(cost, ManaSpendContext.None), context, null);
        request.Options.AutoPayUnavailable!.Text.Should().Contain("Choose mana abilities");
        var tower = request.Abilities.Single(offer => offer.Source.Name == "Phyrexian Tower" && offer.Makes.Count == 2);
        var kept = game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Creature 0");
        var chosen = game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Creature 2");
        var plan = request.PlanWith([tower.Use with { CostObjects = [chosen] }]);
        request.Check(PaymentAnswer.Of(plan)).Should().BeNull();
        plan.Activations.Single().CostObjects.Should().Equal(chosen);

        (await Payment.ExecuteAsync(request.Cost, plan, context, game.Context())).Paid.Should().BeTrue();
        chosen.Zone.Should().Be(ZoneType.Graveyard);
        kept.Zone.Should().Be(ZoneType.Battlefield);
    }

    private void Check(TestGame game, string source, int count, string symbols, bool payable, int cap)
    {
        var cost = ManaCost.Parse(symbols);
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var plan = Search(game, Options(game, cost), cost);
        var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
        output.WriteLine($"{source}, {count} creatures, {cost}: {states} states");
        states.Should().BeLessThan(cap);
        (plan is not null).Should().Be(payable);
    }

    private static TestGame Board(string source, int count)
    {
        var game = new TestGame();
        foreach (var name in new[] { "Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns", source })
            Ready(game, name);
        game.Place(game.Bob, "Island");
        for (var i = 0; i < count; i++)
            CreatureAt(game, i);
        return game;
    }

    private static Permanent Ready(TestGame game, string name)
    {
        var card = (Permanent)game.Place(game.Alice, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static Creature CreatureAt(TestGame game, int i)
    {
        var creature = game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", 1 + i, 2 + i % 3));
        creature.ClearSummoningSickness();
        return creature;
    }

    private static List<IManaAbility>? Search(TestGame game, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        ManaCost cost, ManaSpendContext? spend = null) =>
        ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, options, cost, spend,
            everySource: false, required: -1, manual: false, keepLastLife: false, reservedLife: 0);

    private static IReadOnlyList<IReadOnlyList<IManaAbility>> Options(TestGame game, ManaCost cost)
    {
        var payer = game.Alice;
        var search = PaymentContext.For(payer).Search;
        return Payment.ManaSources(payer).Select(card => search.ManualAbilities(payer, card, null, cost))
            .Where(group => group.Count != 0).ToArray();
    }
}
