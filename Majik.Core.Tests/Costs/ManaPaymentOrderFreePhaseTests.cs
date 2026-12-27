using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tests.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5862 — an order-free source (tap only, costing life, damage to you or
/// energy) beside a filter is decided once, with the plain ones (CR 601.2g), and
/// no longer multiplies the search in order. Where the order can matter it stays
/// in the search: beside an ability with an opaque condition, and, for damage,
/// beside one that pays life when the life total is low. States are asserted,
/// never time (#5435).
/// </summary>
public sealed class ManaPaymentOrderFreePhaseTests(ITestOutputHelper output)
{
    private readonly record struct Answer(bool Ok, SourceChoice Payment, long States, long Ordered)
    {
        public IReadOnlyList<IManaAbility> Steps => Payment.Steps ?? [];
        public int Count => Steps.Count;
        public int LifePaid => Steps.Sum(a => a.ExtraCost is { DamageToController: 0 } price ? price.Life : 0);
        public int Damage => Steps.Sum(a => a.ExtraCost?.DamageToController ?? 0);
        public IEnumerable<string> Names => Steps.Select(a => ((ICard)a.Source).Name);
    }

    private static readonly string[] Painlands =
    [
        "Underground River", "Shivan Reef", "Adarkar Wastes", "Yavimaya Coast", "Karplusan Forest", "Caves of Koilos",
    ];

    private Answer Ask(TestGame game, Player payer, string cost, ManaSpendContext? spend = null)
    {
        ManaPaymentResolver.ResetSearchStates();
        var ok = new ManaPaymentResolver(game.Services.Effects)
            .TryAutoSelectSources(payer, ManaCost.Parse(cost), out var payment, exclude: null, spend);
        var answer = new Answer(ok, payment, ManaPaymentResolver.SearchStatesTotal, ManaPaymentResolver.OrderedSearchStatesTotal);
        output.WriteLine($"{cost}: {(ok ? $"yes, {answer.Count} sources, life {answer.LifePaid}, damage {answer.Damage}" : "no")}, "
            + $"{answer.States} states, {answer.Ordered} ordered");
        return answer;
    }

    private static List<Permanent> Place(TestGame game, string name, int count = 1) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, name)).ToList();

    private static void PlacePainlands(TestGame game, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, Painlands[i % Painlands.Length]);
    }

    // The measured board of #5862: no plain land, and it did not finish.
    [Theory]
    [InlineData("{9}{U}{B}", false)]
    [InlineData("{8}{U}{B}", true)]
    public void ASignetBesidePainlandsAndConfluences_IsAnsweredWithinTheBound(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        PlacePainlands(game, 6);
        Place(game, "Mana Confluence", 3);

        var answer = Ask(game, game.Alice, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(5_000);
        if (!pays) return;
        answer.Count.Should().Be(10);
        // Every source is needed, and the two coloured symbols can come from
        // the Signet: nothing is taken.
        (answer.LifePaid + answer.Damage).Should().BeLessThanOrEqualTo(3, "the Confluences alone make no free mana");
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, ManaCost.Parse(cost), []).Should().BeTrue();
    }

    [Fact]
    public void TheStates_GrowPolynomiallyWithTheOrderFreeSources()
    {
        long States(int pairs)
        {
            using var game = new TestGame();
            Place(game, "Dimir Signet");
            PlacePainlands(game, pairs);
            Place(game, "Mana Confluence", pairs);
            var sources = 2 * pairs + 1;
            var answer = Ask(game, game.Alice, $"{{{sources}}}{{U}}{{B}}");
            answer.Ok.Should().BeFalse("a Signet and {0} lands make {1} mana", 2 * pairs, sources);
            return answer.States;
        }

        var states = new[] { 3, 6 }.ToDictionary(k => k, States);

        // Degree at most 4: (sources used, life and damage) over two pips.
        states[6].Should().BeLessThanOrEqualTo(16 * states[3]);
    }

    [Fact]
    public void ASignetBesidePainlandsAndPlainLands_IsAnsweredWithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        PlacePainlands(game, 4);
        Place(game, "Taiga", 6);

        var answer = Ask(game, game.Alice, "{8}{U}{U}{B}");

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(11);
        answer.Damage.Should().BeLessThanOrEqualTo(1);
        answer.States.Should().BeLessThan(5_000);
    }

    // CR 119.4, 107.4f, 601.2h — the same verdicts, sources and price as the
    // search over every source, on boards it can still finish.
    [Theory]
    [InlineData(4, true, "{2}{U}{B}")]
    [InlineData(1, true, "{2}{U}{B}")]
    [InlineData(2, true, "{3}{U}{U}")]
    [InlineData(1, false, "{3}{U}{U}")]
    [InlineData(3, false, "{1}{U/P}{B/P}")]
    [InlineData(5, false, "{4}{U/P}{B/P}")]
    [InlineData(5, true, "{4}{U/P}{U/P}")]
    [InlineData(2, false, "{5}{B}")]
    public void WithLifeKeptOrOwed_TheVerdictAndPriceAreTheSame(int life, bool keep, string cost)
    {
        using var game = new TestGame(new(Life: life));
        game.Alice.AutoPayKeepsLastLife = keep;
        Place(game, "Dimir Signet");
        Place(game, "Mana Confluence", 2);
        Place(game, "Underground River");
        Place(game, "Taiga", 2);

        var now = Ask(game, game.Alice, cost);
        Answer before;
        using (ManaPaymentResolver.WithoutPlainPhase()) before = Ask(game, game.Alice, cost);

        now.Ok.Should().Be(before.Ok);
        if (!now.Ok) return;
        now.Count.Should().Be(before.Count);
        (now.LifePaid + now.Damage).Should().BeLessThanOrEqualTo(before.LifePaid + before.Damage);
        (now.Payment.PhyrexianLife ?? []).Should().Equal(before.Payment.PhyrexianLife ?? []);
    }

    // CR 601.2g — an ability with an opaque condition may not be activated
    // after life is paid or damage dealt, so beside one the order-free sources
    // keep their place in the search.
    [Theory]
    [InlineData("{U}{B}{G}", true)]
    [InlineData("{2}{U}{G}", true)]
    [InlineData("{G}{G}{U}", true)]
    [InlineData("{3}{U}{G}", false)]
    public void AnOpaqueConditionBesideOrderFreeSources_GivesTheSameAnswer(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Opaque(game, "{G}");
        Place(game, "Mana Confluence");
        Place(game, "Underground River");

        var now = Ask(game, game.Alice, cost);
        Answer before;
        using (ManaPaymentResolver.WithoutPlainPhase()) before = Ask(game, game.Alice, cost);

        before.Ok.Should().Be(pays);
        now.Ok.Should().Be(pays);
        if (!pays) return;
        now.Count.Should().Be(before.Count);
        (now.LifePaid + now.Damage).Should().Be(before.LifePaid + before.Damage);
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, ManaCost.Parse(cost), []).Should().BeTrue();
    }

    /// <summary>"{T}: Add [mana]. Activate only if ..." with a condition the
    /// search cannot read.</summary>
    private static void Opaque(TestGame game, string mana)
    {
        var card = game.Place(game.Alice, new Artifact("Test opaque rock", "{2}"));
        card.AddAbility(new ManaAbility(card, game.Alice, ManaCost.Parse(mana), () => true));
    }

    // CR 119.4, 120.3 — Spire of Industry pays life and is searched in order: at
    // 1 life it must be activated before the painland deals its damage.
    [Theory]
    [InlineData(1, "{R}{R}")]
    [InlineData(2, "{R}{R}")]
    [InlineData(20, "{R}{R}")]
    [InlineData(1, "{1}{U}{B}{R}")]
    public void ALifePayingAbilityInTheSearch_IsStillPaidBeforeTheDamage(int life, string cost)
    {
        using var game = new TestGame(new(Life: life));
        Place(game, "Dimir Signet");
        Place(game, "Spire of Industry");
        Place(game, "Shivan Reef");
        Place(game, "Underground River");

        var now = Ask(game, game.Alice, cost);
        Answer before;
        using (ManaPaymentResolver.WithoutPlainPhase()) before = Ask(game, game.Alice, cost);

        now.Ok.Should().Be(before.Ok);
        now.Ok.Should().BeTrue();
        now.Count.Should().Be(before.Count);
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, ManaCost.Parse(cost), []).Should().BeTrue();
    }

    // With life to spare for every source, the damage sources are decided first
    // beside the Spire too.
    [Fact]
    public void ALifePayingAbilityInTheSearch_WithAmpleLife_StaysWithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Spire of Industry");
        PlacePainlands(game, 9);

        var answer = Ask(game, game.Alice, "{11}{U}{B}");

        answer.Ok.Should().BeFalse("a Signet, the Spire and nine lands make eleven mana");
        answer.States.Should().BeLessThan(5_000);
    }

    // CR 107.14 — energy: one Aether Hub has the energy.
    [Theory]
    [InlineData("{U}{B}{R}", true)]
    [InlineData("{2}{R}{R}", false)]
    public void EnergySourcesBesideASignet_ShareTheEnergy(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Aether Hub", 3);
        game.Alice.GainEnergy(1);

        var answer = Ask(game, game.Alice, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(1_000);
    }

    // CR 601.2g — the sources a player names are all used.
    [Theory]
    [InlineData("{8}{U}{B}", true)]
    [InlineData("{9}{U}{B}", false)]
    public void NamedOrderFreeSources_AreAllUsed_WithinTheBound(string cost, bool pays)
    {
        using var game = new TestGame();
        var named = Place(game, "Dimir Signet").Concat(Place(game, "Mana Confluence", 3))
            .Concat(Painlands.Select(name => (Permanent)game.Place(game.Alice, name))).Cast<ICard>().ToList();

        ManaPaymentResolver.ResetSearchStates();
        var ok = new ManaPaymentResolver(game.Services.Effects).SourcesPay(game.Alice, ManaCost.Parse(cost), named);
        output.WriteLine($"named {cost}: {ok}, {ManaPaymentResolver.SearchStatesTotal} states");

        ok.Should().Be(pays);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThan(5_000);
    }

    // The bot's search: a copy of the game gives the same answer and steps.
    [Theory]
    [InlineData("{8}{U}{B}")]
    [InlineData("{9}{U}{B}")]
    public void ACopyOfTheGame_GivesTheSameAnswerAndSteps(string cost)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        PlacePainlands(game, 6);
        Place(game, "Mana Confluence", 3);
        var live = Ask(game, game.Alice, cost);

        using var copy = new GameCopy(game);
        var ok = new ManaPaymentResolver(copy.Services.Effects)
            .TryAutoSelectSources(copy.Of(game.Alice), ManaCost.Parse(cost), out var copied);

        ok.Should().Be(live.Ok);
        (copied.Steps ?? []).Select(a => (((ICard)a.Source).Name, a.ManaGenerated.ToString()))
            .Should().Equal(live.Steps.Select(a => (((ICard)a.Source).Name, a.ManaGenerated.ToString())));
    }
    // #5862 — an offer's affordability check needs yes or no: it stops at its
    // first witness, and does not go on to look for the cheapest payment the
    // way auto-pay does (a seeded Commander game: a painland, Barbarian Ring
    // and two Treasures).
    [Theory]
    [InlineData("{4}{R}{W}", true)]
    [InlineData("{5}{R}{W}", true)]
    [InlineData("{6}{R}{W}", false)]
    public void AnAffordabilityCheck_StopsAtItsFirstWitness(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Battlefield Forge");
        Place(game, "Barbarian Ring");
        Place(game, "Mountain", 2);
        Place(game, "Plains");
        using (game.Game.EnterScope())
        {
            Majik.Core.Primitives.Fx.CreateTreasure(game.Alice, game.Services.Zones);
            Majik.Core.Primitives.Fx.CreateTreasure(game.Alice, game.Services.Zones);
        }
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var manaCost = ManaCost.Parse(cost);

        ManaPaymentResolver.ResetSearchStates();
        var affordable = new ManaAvailability(resolver.Context(game.Alice)).CanPayWithAnySource(manaCost, ManaSpendContext.None);
        output.WriteLine($"{cost}: offer {affordable}, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered states");

        using var scope = game.Game.EnterScope();
        var options = game.Alice.Zones.Battlefield.CardsView.ToList()
            .Select(card => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
                .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, game.Alice))
                .SelectMany(a => ProjectedManaAbility.For(a, null, includeFeeders: true, demand: manaCost.MaximumManaPayment))
                .ToList())
            .Where(group => group.Count > 0).ToList();
        (List<IManaAbility>? Found, long States) Search(bool anyWitness)
        {
            // The offer can now use the compact solver on this board. Compare
            // first-witness and cheapest search in the ordered fallback itself.
            using var ordered = ManaPaymentResolver.WithoutPlainPhase();
            ManaPaymentResolver.ResetSearchStates();
            var found = ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, options, manaCost, null,
                everySource: false, required: -1, manual: false, keepLastLife: false, reservedLife: 0,
                anyWitness: anyWitness);
            return (found, ManaPaymentResolver.OrderedSearchStatesTotal);
        }
        var witness = Search(anyWitness: true);
        var cheapest = Search(anyWitness: false);
        output.WriteLine($"{cost}: witness {witness.Found is not null}, {witness.States} ordered states; "
            + $"cheapest {cheapest.Found is not null}, {cheapest.States} ordered states");

        affordable.Should().Be(pays ? ManaAffordability.Payable : ManaAffordability.Impossible);
        (witness.Found is not null).Should().Be(pays);
        (cheapest.Found is not null).Should().Be(pays);
        witness.States.Should().BeLessThanOrEqualTo(cheapest.States);
        if (pays) witness.States.Should().BeLessThan(cheapest.States, "the first witness ends a yes/no question");
    }
}
