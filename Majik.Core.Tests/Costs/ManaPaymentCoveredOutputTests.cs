using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// CR 601.2g, 106.4 — a choice of sources that does not try an output another
/// ability of the same source covers finds the sources the full search finds.
/// </summary>
public sealed class ManaPaymentCoveredOutputTests(ITestOutputHelper output)
{
    // What makes the search go in order: a read of the board, or a price that names colors.
    private static readonly string[] Ordering = ["Glitters", "Boros Signet", "Gruul Signet", "Dimir Signet", "Fire-Lit Thicket"];

    // Plain and snow lands, damage and life, mana only some spells may use, sources that sacrifice others, a grant whose
    // source can leave, a replaced or added output, a second reader, a condition, and a reader of the pool.
    private static readonly string[] Cards =
    [
        "Forest", "Island", "Snow-Covered Mountain", "Treasure", "Treasure", "Sol Ring", "Gruul Turf", "Karplusan Forest",
        "Taiga", "Gruul Signet", "Dimir Signet", "Boros Signet", "Mana Confluence", "City of Brass", "Ancient Tomb",
        "Bleachbone Verge", "Glitters", "Whisperer of the Wilds", "Eldrazi Temple", "Delighted Halfling", "Ancient Ziggurat",
        "Cavern of Souls", "Krark-Clan Ironworks", "Ashnod's Altar", "Phyrexian Tower", "Dryad of the Ilysian Grove",
        "Chromatic Lantern", "Damping Sphere", "Wild Growth", "Springleaf Drum", "Mox Opal", "Eldrazi Spawn",
        "Goldspan Dragon", "Omnath, Locus of Mana",
    ];

    private static readonly string[] Costs =
    [
        "{U}{U}", "{3}", "{4}{G}", "{W}{U}", "{2}{B}{R}", "{R/G}{R/G}", "{1}{W/U}", "{6}", "{5}{G}{G}", "{2}{U}{U}{U}",
        "{8}", "{4}{R}{R}", "{W}{U}{B}{R}{G}", "{2}{S}", "{2/W}{2/U}", "{3}{C}", "{C}{C}", "{G/U}{2}{B}", "{1}{G/P}{U/P}", "{7}{G}",
    ];

    private static TestGame Board(int seed, out ManaCost cost, out ManaSpendContext spend)
    {
        var random = new System.Random(seed);
        var game = new TestGame();
        Place(game, random.Next(8) == 0 ? "Chromatic Lantern" : "Goldspan Dragon");
        for (var i = random.Next(1, 5); i > 0; i--) Place(game, "Treasure");
        if (random.Next(4) != 0) Place(game, Ordering[random.Next(Ordering.Length)]);
        for (var i = random.Next(0, 4); i > 0; i--) Place(game, Cards[random.Next(Cards.Length)]);
        cost = ManaCost.Parse(Costs[random.Next(Costs.Length)]);
        spend = random.Next(3) == 0
            ? ManaSpendContext.ForProspectiveCast(game.Place(game.Alice, "Grizzly Bears", Majik.Core.Zones.ZoneType.Hand), game.Alice) : ManaSpendContext.None;
        return game;
    }

    private static void Place(TestGame game, string name)
    {
        var you = game.Alice;
        switch (name)
        {
            case "Treasure": TokenFactory.CreateTreasure(you, game.Services.Zones); break;
            case "Eldrazi Spawn": TokenFactory.CreateEldraziSpawn(you, game.Services.Zones).ClearSummoningSickness(); break;
            case "Glitters":
                ((Permanent)game.Place(you, "All That Glitters")).AttachTo((Permanent)game.Place(you, "Grizzly Bears"));
                ((Permanent)game.Place(you, "Whisperer of the Wilds")).ClearSummoningSickness();
                break;
            case "Wild Growth":
                ((Permanent)game.Place(you, "Wild Growth")).AttachTo((Permanent)game.Place(you, "Karplusan Forest"));
                break;
            // These have a static ability, which only applies once they have entered.
            case "Goldspan Dragon" or "Chromatic Lantern" or "Dryad of the Ilysian Grove" or "Damping Sphere":
                game.Enter(you, name);
                break;
            // The card is not implemented: +1/+1 for each unspent green mana, registered here.
            case "Omnath, Locus of Mana":
                game.Services.Effects.Register(PtEffects.ForEach((Permanent)game.Place(you, name), Quantity.Unspent(ManaColor.Green), 1, 1));
                break;
            default: (game.Place(you, name) as Permanent)?.ClearSummoningSickness(); break;
        }
    }

    private static IReadOnlyList<ICard>? Choose(TestGame game, ManaCost cost, ManaSpendContext? spend = null) =>
        PaymentContext.For(game.Alice).Search.SelectSourcesAllowing(game.Alice, cost, BotManaPolicy.MadeToBeSpent, spend: spend);

    private static (int Sources, int Treasures)? Size(IReadOnlyList<ICard>? sources) =>
        sources is null ? null : (sources.Count, sources.Count(card => card.Name == "Treasure"));

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void OnRandomBoards_AsManySourcesAndTreasuresAreChosen(int first)
    {
        const int cap = 4000, boards = 400;
        int paid = 0, refused = 0, narrowed = 0, capped = 0;
        for (var seed = first; seed < first + boards; seed++)
        {
            using var game = Board(seed, out var cost, out var spend);
            var board = $"seed {seed} {cost}{(spend.Spell is null ? "" : " for a creature spell")}: "
                + string.Join(", ", game.Alice.Zones.Battlefield.GetCards().Select(card => card.Name));

            using var limit = ManaPaymentResolver.WithStateCap(cap);
            ManaPaymentResolver.ResetSearchStates();
            var chosen = Choose(game, cost, spend);
            var with = ManaPaymentResolver.SearchStatesTotal;
            ManaPaymentResolver.ResetSearchStates();
            IReadOnlyList<ICard>? full;
            using (ManaPaymentResolver.WithCoveredOutputs()) full = Choose(game, cost, spend);
            var without = ManaPaymentResolver.SearchStatesTotal;
            if (with >= cap || without >= cap) { capped++; continue; }

            Size(chosen).Should().Be(Size(full), board);
            if (with < without) narrowed++;
            if (chosen is null) { refused++; continue; }
            paid++;
            // A bot names the sources chosen: that payment is taken.
            AssertTaken(game, cost, spend, chosen, board);
        }
        output.WriteLine($"paid {paid}, refused {refused}, fewer states on {narrowed}, over the cap {capped}");
        paid.Should().BeGreaterThan(boards / 4);
        refused.Should().BeGreaterThan(boards / 20);
        narrowed.Should().BeGreaterThan(boards / 8);
        capped.Should().BeLessThan(boards / 50);
    }

    // Boards that only pay with an output a careless rule would leave out.
    [Theory]
    // CR 106.4, 613. Omnath has power 4 only while three green mana is unspent, and Whisperer then makes two. No color
    // is named, but which color the Treasures make decides.
    [InlineData("{5}", "Omnath, Locus of Mana", "Whisperer of the Wilds", "Treasure", "Treasure", "Treasure")]
    // CR 602.5b. Whisperer's two mana is closed: no creature has power 4.
    [InlineData("{1}{G}", "Glitters", "Eldrazi Spawn")]
    public void AnOutputThatIsNotCoveredIsTried(string text, params string[] names)
    {
        using var game = new TestGame();
        foreach (var name in names) Place(game, name);
        var cost = ManaCost.Parse(text);

        var chosen = Choose(game, cost);

        chosen.Should().NotBeNull();
        using (ManaPaymentResolver.WithCoveredOutputs()) Size(Choose(game, cost)).Should().Be(Size(chosen));
        AssertTaken(game, cost, ManaSpendContext.None, chosen!, text);
    }

    // CR 601.2g, 106.4. A named plan is not searched past the point its sources cannot reach the cost, or past
    // one no plan could better. On boards of every kind, naming any of the sources, the plan is the one the search
    // that goes on finds, step for step and unit for unit, and the same namings are refused.
    [Theory]
    [InlineData(2000)]
    [InlineData(3000)]
    [InlineData(4000)]
    public void OnRandomBoards_TheNamedPlanIsTheSameWithoutTheOutputBound(int first)
    {
        const int cap = 4000, boards = 400;
        int paid = 0, refused = 0, narrowed = 0, capped = 0;
        for (var seed = first; seed < first + boards; seed++)
        {
            using var game = Board(seed, out var cost, out var spend);
            var random = new System.Random(seed);
            var all = game.Alice.Zones.Battlefield.GetCards()
                .Where(card => Payment.AbilitiesOf(card, PaymentContext.For(game.Alice).Layers).Count > 0).ToList();
            // Every source half the time, else some of them.
            var named = random.Next(2) == 0 ? all : all.Where(_ => random.Next(4) != 0).ToList();
            if (named.Count == 0) continue;
            var board = $"seed {seed} {cost}{(spend.Spell is null ? "" : " for a creature spell")}: "
                + string.Join(", ", game.Alice.Zones.Battlefield.GetCards().Select(card => card.Name))
                + $"; naming {string.Join(", ", named.Select(card => card.Name))}";
            var total = TotalCost.OfMana(cost, spend);
            var context = PaymentContext.For(game.Alice);

            using var limit = ManaPaymentResolver.WithStateCap(cap);
            ManaPaymentResolver.ResetSearchStates();
            var plan = Payment.PlanFrom(total, context, named);
            var with = ManaPaymentResolver.SearchStatesTotal;
            ManaPaymentResolver.ResetSearchStates();
            PaymentPlan full;
            using (ManaPaymentResolver.WithoutOutputBound()) full = Payment.PlanFrom(total, context, named);
            var without = ManaPaymentResolver.SearchStatesTotal;
            if (without >= cap) { capped++; continue; }

            Text(plan).Should().Be(Text(full), board);
            with.Should().BeLessThanOrEqualTo(without, board);
            if (with < without) narrowed++;
            if (Payment.Validate(total, plan, context).Problem is null) paid++; else refused++;
        }
        output.WriteLine($"paid {paid}, refused {refused}, fewer states on {narrowed}, over the cap {capped}");
        paid.Should().BeGreaterThan(boards / 8);
        refused.Should().BeGreaterThan(boards / 4);
        narrowed.Should().BeGreaterThan(boards / 8);
        capped.Should().BeLessThan(boards / 20);
    }

    // CR 106.12, 605.4a: an amount multiplied by a replacement, or added to by a triggered mana ability, is
    // in what an ability shows when the payment begins.
    [Theory]
    [InlineData("Mana Reflection")]
    [InlineData("Mirari's Wake")]
    public void BesideAMultiplier_TheNamedPlanIsTheSameWithoutTheOutputBound(string multiplier)
    {
        using var game = new TestGame();
        game.Enter(game.Alice, multiplier);
        foreach (var name in new[] { "Goldspan Dragon", "Glitters", "Treasure", "Treasure", "Treasure", "Forest", "Gruul Turf" })
            Place(game, name);
        var context = PaymentContext.For(game.Alice);
        var named = game.Alice.Zones.Battlefield.GetCards()
            .Where(card => Payment.AbilitiesOf(card, context.Layers).Count > 0).ToList();

        var paid = 0;
        for (var amount = 4; amount <= 30; amount++)
        {
            var total = TotalCost.OfMana(ManaCost.Parse($"{{{amount}}}{{R}}{{G}}"), ManaSpendContext.None);
            var plan = Payment.PlanFrom(total, context, named);
            using (ManaPaymentResolver.WithoutOutputBound())
                Text(plan).Should().Be(Text(Payment.PlanFrom(total, context, named)), $"{amount} beside {multiplier}");
            if (Payment.Validate(total, plan, context).Problem is null) paid++;
        }
        paid.Should().BeInRange(5, 26);
    }

    private static string Text(PaymentPlan plan) =>
        string.Join(";", plan.Activations.Select(use => $"{use.Source.CardId}.{use.Ability}.{use.Output}."
            + $"{string.Join("", (use.ActivationPayment ?? []).Select(unit => unit.Color))}."
            + string.Join(",", (use.CostObjects ?? []).Select(card => card.InstanceId))))
        + "|" + string.Join(";", plan.Assignments.Select(a => $"{a.Unit.Color}{a.Unit.Source.CardId}{a.Pays}"));

    private static void AssertTaken(TestGame game, ManaCost cost, ManaSpendContext spend, IReadOnlyList<ICard> chosen, string board)
    {
        var total = TotalCost.OfMana(cost, spend);
        var context = PaymentContext.For(game.Alice);
        Payment.Validate(total, Payment.PlanFrom(total, context, chosen), context).Problem.Should().BeNull(board);
    }

    // CR 106.4. Omnath reads the unspent green mana, so nothing is left out: the
    // answer is the full search's, source for source and state for state.
    [Theory]
    [InlineData("{1}{G}")]
    [InlineData("{5}{G}{G}")]
    public void BesideAPoolReader_TheSearchIsTheFullOne(string text)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Goldspan Dragon", "Omnath, Locus of Mana", "Gruul Signet", "Forest", "Treasure", "Treasure", "Treasure" })
            Place(game, name);
        var cost = ManaCost.Parse(text);

        ManaPaymentResolver.ResetSearchStates();
        var chosen = Choose(game, cost);
        var states = ManaPaymentResolver.SearchStatesTotal;
        ManaPaymentResolver.ResetSearchStates();
        IReadOnlyList<ICard>? full;
        using (ManaPaymentResolver.WithCoveredOutputs()) full = Choose(game, cost);

        chosen.Should().NotBeNull().And.Equal(full);
        states.Should().Be(ManaPaymentResolver.SearchStatesTotal);
    }
}
