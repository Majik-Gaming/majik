using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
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
    private static readonly string[] Cards =
    [
        "Forest", "Island", "Mountain", "Treasure", "Treasure", "Sol Ring", "Gruul Turf", "Karplusan Forest",
        "Taiga", "Gruul Signet", "Dimir Signet", "Fire-Lit Thicket", "Whisperer of the Wilds", "Mana Confluence",
        "Bleachbone Verge", "Glitters",
    ];

    private static readonly string[] Costs =
    [
        "{R}", "{U}{U}", "{1}{R}", "{3}", "{4}{G}", "{W}{U}", "{2}{B}{R}", "{R/G}{R/G}", "{1}{W/U}", "{6}", "{5}{G}{G}",
        "{R/P}", "{2}{U}{U}{U}",
    ];

    private static TestGame Board(int seed, out ManaCost cost)
    {
        var random = new System.Random(seed);
        var game = new TestGame();
        game.Place(game.Alice, "Goldspan Dragon");
        for (var i = random.Next(1, 4); i > 0; i--) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        for (var i = random.Next(1, 5); i > 0; i--)
        {
            var name = Cards[random.Next(Cards.Length)];
            if (name == "Treasure") TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
            else if (name == "Glitters")
                ((Permanent)game.Place(game.Alice, "All That Glitters")).AttachTo((Permanent)game.Place(game.Alice, "Grizzly Bears"));
            else (game.Place(game.Alice, name) as Permanent)?.ClearSummoningSickness();
        }
        cost = ManaCost.Parse(Costs[random.Next(Costs.Length)]);
        return game;
    }

    private static IReadOnlyList<ICard>? Choose(TestGame game, ManaCost cost) => PaymentContext.For(game.Alice).Search
        .SelectSourcesAllowing(game.Alice, cost, BotManaPolicy.MadeToBeSpent);

    private static (int Sources, int Treasures)? Size(IReadOnlyList<ICard>? sources) =>
        sources is null ? null : (sources.Count, sources.Count(card => card.Name == "Treasure"));

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void OnRandomBoards_AsManySourcesAndTreasuresAreChosen(int first)
    {
        int paid = 0, refused = 0;
        long with = 0, without = 0;
        for (var seed = first; seed < first + 400; seed++)
        {
            using var game = Board(seed, out var cost);
            var board = $"seed {seed} {cost}: "
                + string.Join(", ", game.Alice.Zones.Battlefield.GetCards().Select(card => card.Name));

            ManaPaymentResolver.ResetSearchStates();
            var chosen = Choose(game, cost);
            with += ManaPaymentResolver.SearchStatesTotal;
            ManaPaymentResolver.ResetSearchStates();
            IReadOnlyList<ICard>? full;
            using (ManaPaymentResolver.WithCoveredOutputs()) full = Choose(game, cost);
            without += ManaPaymentResolver.SearchStatesTotal;

            Size(chosen).Should().Be(Size(full), board);
            if (chosen is null) { refused++; continue; }
            paid++;
            TestPayments.Request(game.Alice, cost)
                .PlanFrom(chosen).Should().NotBeNull(board);
        }
        output.WriteLine($"paid {paid}, refused {refused}, states {with} against {without}");
        paid.Should().BeGreaterThan(100);
        refused.Should().BeGreaterThan(20);
        with.Should().BeLessThan(without);
    }

    // CR 106.4. Omnath reads the unspent green mana, so nothing is left out: the
    // answer is the full search's, source for source and state for state.
    [Theory]
    [InlineData("{1}{G}")]
    [InlineData("{5}{G}{G}")]
    public void BesideAPoolReader_TheSearchIsTheFullOne(string text)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Goldspan Dragon");
        game.Place(game.Alice, "Omnath, Locus of Mana");
        game.Place(game.Alice, "Gruul Signet");
        game.Place(game.Alice, "Forest");
        for (var i = 0; i < 3; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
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
