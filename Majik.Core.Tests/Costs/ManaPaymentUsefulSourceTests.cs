using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// CR 601.2g, 107.4f — the prompt's payable-source list is bounded: the floating
/// mana that pays part or all of a cost must not make it search every way to
/// feed a filter. States are asserted, never time (#5435).
/// </summary>
public sealed class ManaPaymentUsefulSourceTests(ITestOutputHelper output)
{
    private static List<Permanent> Place(TestGame game, string name, int count = 1) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, name)).ToList();

    private static List<Permanent> Treasures(TestGame game, int count) => Enumerable.Range(0, count)
        .Select(_ => (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)).ToList();

    private (ManaPaymentOptions Options, long States) List(TestGame game, string cost)
    {
        ManaPaymentResolver.ResetSearchStates();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var options = new ManaPaymentResolver(game.Services.Effects)
            .OptionsFor(game.Alice, ManaCost.Parse(cost), spend: null, exclude: null, autoAvailable: true);
        var states = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"{cost}: {states} states, {(GC.GetAllocatedBytesForCurrentThread() - before) >> 20} MB, "
            + $"listed [{string.Join(", ", options.Sources.Select(s => s.Source.Name))}]");
        return (options, states);
    }

    // Gut Shot with {R}{G}{G} floating: no source can help a payment the pool
    // already makes.
    [Fact]
    public void APhyrexianCostTheFloatingManaPays_IsListedWithFewStates()
    {
        using var game = new TestGame();
        Place(game, "Forest", 8);
        Place(game, "Gruul Signet");
        Treasures(game, 1);
        game.AddMana(game.Alice, "RGG");

        var (options, states) = List(game, "{R/P}");

        states.Should().BeLessThan(1_000);
        options.Sources.Should().BeEmpty();
    }

    // ── The list against an exhaustive one ──────────────────────────────

    // CR 601.2g, 107.4f: per split the floating mana does not pay, the sources
    // of every subset the payment accepts, searched one by one.
    private static HashSet<ICard> Accepted(ManaPaymentResolver resolver, Player payer, ManaCost cost,
        ManaSpendContext spend, IReadOnlyList<ICard> cards, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        ICard? exclude)
    {
        var accepted = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        var pool = payer.SpendablePool(spend);
        foreach (var split in cost.PhyrexianSplits())
        {
            var mana = cost.PayPhyrexian(split);
            if (!LifePayment.CanPay(payer, 2 * split.Count) || pool.CanPay(mana)) continue;
            for (var subset = 1; subset < 1 << cards.Count; subset++)
            {
                var named = Enumerable.Range(0, cards.Count).Where(i => (subset & 1 << i) != 0).ToList();
                if (named.All(i => accepted.Contains(cards[i]))) continue;
                if (ManaPaymentResolver.FindPayment(payer.ManaPool, named.Select(i => options[i]).ToList(), mana, spend,
                        everySource: true, manual: true, reservedLife: 2 * split.Count) is null)
                    continue;
                foreach (var i in named) accepted.Add(cards[i]);
                resolver.OneCannotHelp(payer, mana, named.Select(i => cards[i]).ToList(),
                    named.Select(i => options[i]).ToList(), spend, pool).Should().BeFalse("the proof rules out none of them");
                // With no life to reserve, this is the judge a named answer gets.
                if (split.Count == 0)
                    resolver.ProblemWith(payer, mana, named.Select(i => cards[i]).ToList(), spend, exclude, "x")
                        .Should().BeNull();
            }
        }
        return accepted;
    }

    private (int Listed, int Unlisted) Compare(TestGame game, string text, ManaSpendContext? context = null,
        ICard? exclude = null, string label = "")
    {
        var alice = game.Alice;
        var spend = context ?? ManaSpendContext.None;
        var cost = ManaCost.Parse(text);
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var candidates = Payment.ManaSources(alice).Where(p => !ReferenceEquals(p, exclude))
            .Select(p => (Card: (ICard)p, Abilities: resolver.ManualAbilities(alice, p, spend, cost)))
            .Where(c => c.Abilities.Count != 0).ToList();
        var cards = candidates.Select(c => c.Card).ToList();
        var options = candidates.Select(c => c.Abilities).ToList();
        // A board with nothing to order and no filter is listed as before.
        if (!ManaPaymentResolver.NeedsOrderedSearch(options, spend) && !options.Any(g => g.Any(a => a.ExtraCost?.Mana != null)))
            return (0, 0);

        ManaPaymentResolver.ResetSearchStates();
        var listed = resolver.OptionsFor(alice, cost, spend, exclude, autoAvailable: true).Sources
            .Select(s => s.Source).ToList();
        var cut = resolver.ListQuestionsCut;
        var expected = Accepted(resolver, alice, cost, spend, cards, options, exclude);

        var board = $"{label} {text} floating {alice.ManaPool.Counts} life {alice.LifeTotal} "
            + string.Join(", ", cards.Select(c => c.Name));
        cut.Should().Be(0, board);
        listed.Should().Equal(cards.Where(expected.Contains), board);
        return (listed.Count, cards.Count - listed.Count);
    }

    private static readonly string[] RandomSources =
    [
        "Forest", "Island", "Mountain", "Swamp", "Plains", "Treasure", "Sol Ring", "Gruul Turf", "Karplusan Forest",
        "Gruul Signet", "Dimir Signet", "Prophetic Prism", "Fire-Lit Thicket", "Cavern of Souls", "Mana Confluence",
    ];

    private static readonly string[] RandomCosts =
    [
        "{R}", "{U}{U}", "{1}{R}", "{2}{U}", "{G}{G}", "{3}", "{W}{U}", "{2}{B}{R}", "{R/G}{R/G}", "{1}{W/U}",
        "{R/P}", "{1}{R/P}", "{1}{B/P}{B/P}", "{G/P}{G/P}",
    ];

    private static ICard Put(TestGame game, string name) => name == "Treasure"
        ? TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)
        : game.Place(game.Alice, name);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OnRandomBoards_TheListIsExactlyTheExhaustiveOne(int seed)
    {
        var random = new System.Random(seed);
        int listed = 0, unlisted = 0;
        for (var board = 0; board < 500; board++)
        {
            using var game = new TestGame(new TestSeat(Life: new[] { 1, 3, 20 }[random.Next(3)]));
            var count = random.Next(2, 6);
            for (var i = 0; i < count; i++) Put(game, RandomSources[random.Next(RandomSources.Length)]);
            var floating = string.Concat(Enumerable.Range(0, random.Next(4)).Select(_ => "WUBRGC"[random.Next(6)]));
            if (floating.Length > 0) game.AddMana(game.Alice, floating);

            var (yes, no) = Compare(game, RandomCosts[random.Next(RandomCosts.Length)], label: $"seed {seed} board {board}");
            listed += yes;
            unlisted += no;
        }
        output.WriteLine($"seed {seed}: listed {listed}, unlisted {unlisted}");
        listed.Should().BeGreaterThan(300);
        unlisted.Should().BeGreaterThan(300);
    }

    [Theory]
    // One Signet takes the floating mana while another is paid by the Forest.
    [InlineData("Forest|Gruul Signet|Dimir Signet", "R", "{U}{B}")]
    [InlineData("Forest|Gruul Signet|Dimir Signet", "G", "{2}{U}")]
    [InlineData("Forest|Gruul Signet|Dimir Signet|Izzet Signet", "C", "{U}{U}{R}")]
    // Two filters in a chain.
    [InlineData("Island|Dimir Signet|Fire-Lit Thicket", "U", "{R}{G}")]
    [InlineData("Island|Gruul Signet|Fire-Lit Thicket|Treasure", "U", "{R}{G}")]
    // A filter that takes only its colours.
    [InlineData("Fire-Lit Thicket|Island|Treasure", "R", "{G}{G}")]
    [InlineData("Fire-Lit Thicket|Island|Treasure", "U", "{G}{1}")]
    // Life for {R/P} and for the Confluence: it cannot pay both (CR 119.4).
    [InlineData("Mana Confluence|Gruul Signet|Treasure", "", "{R/P}", 2)]
    [InlineData("Mana Confluence|Gruul Signet|Forest", "", "{1}{R/P}", 2)]
    public void AdversarialBoards_MatchTheExhaustiveList(string names, string floating, string cost, int life = 20)
    {
        using var game = new TestGame(new TestSeat(Life: life));
        foreach (var name in names.Split('|')) Put(game, name);
        if (floating.Length > 0) game.AddMana(game.Alice, floating);

        Compare(game, cost);
    }

    // CR 106.6: restricted mana that cannot pay a filter's price pays the spell.
    [Theory]
    [InlineData("{G}{W}")]
    [InlineData("{2}{R}")]
    public void RestrictedManaThatCannotFeedAFilter_MatchesTheExhaustiveList(string cost)
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Pillar of the Paruns", "Gruul Signet", "Forest", "Treasure" }) Put(game, name);
        game.AddMana(game.Alice, "G");
        var spell = game.Place(game.Alice, "Qasali Pridemage", Majik.Core.Zones.ZoneType.Hand);

        Compare(game, cost, ManaSpendContext.ForProspectiveCast(spell, game.Alice));
    }

    [Fact]
    public void ATreasureWithACounter_AndATappedTwinLand_MatchTheExhaustiveList()
    {
        using var game = new TestGame();
        var forests = Place(game, "Forest", 2);
        forests[0].Tap();
        Place(game, "Gruul Signet");
        var treasures = Treasures(game, 3);
        CountersService.Add(treasures[1], CounterType.Charge);
        game.AddMana(game.Alice, "R");

        Compare(game, "{U}{G}");
        Compare(game, "{R}{R}{G}");
    }

    // CR 602.2b: the source another part of the cost uses is not offered.
    [Fact]
    public void WithItsOnlyFilterExcluded_TheListMatches()
    {
        using var game = new TestGame();
        Place(game, "Forest", 2);
        var signet = Place(game, "Gruul Signet").Single();
        Treasures(game, 1);
        game.AddMana(game.Alice, "R");

        Compare(game, "{R}{G}{G}", exclude: signet);
    }

    // Boards something can change keep the search for each source.
    [Theory]
    [InlineData("Phyrexian Tower")]
    [InlineData("Springleaf Drum")]
    [InlineData("Whisperer of the Wilds")]
    [InlineData("Mox Opal")]
    [InlineData("Goldspan Dragon")]
    public void ABoardThatCanChange_IsStillSearchedForEachSource(string other)
    {
        using var game = new TestGame();
        foreach (var name in new[] { other, "Gruul Signet", "Treasure", "Treasure" }) Put(game, name);
        game.AddMana(game.Alice, "R");
        var alice = game.Alice;
        var spend = ManaSpendContext.None;
        var cost = ManaCost.Parse("{R}{B}{B}");
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var candidates = Payment.ManaSources(alice)
            .Select(p => (Card: (ICard)p, Abilities: resolver.ManualAbilities(alice, p, spend, cost)))
            .Where(c => c.Abilities.Count != 0).ToList();
        var options = candidates.Select(c => c.Abilities).ToList();

        var listed = resolver.OptionsFor(alice, cost, spend, null, autoAvailable: true).Sources.Select(s => s.Source);

        listed.Should().Equal(candidates.Where((c, i) => ManaPaymentResolver.FindPayment(alice.ManaPool, options, cost,
            spend, everySource: false, required: i, manual: true) != null).Select(c => c.Card));
    }

    // ── The bounds ──────────────────────────────────────────────────────

    public static TheoryData<int, int> Boards()
    {
        var data = new TheoryData<int, int>();
        foreach (var treasures in new[] { 1, 3, 5, 7 })
        foreach (var forests in new[] { 8, 12, 20 })
            data.Add(treasures, forests);
        return data;
    }

    private static (TestGame Game, List<Permanent> Treasures) Wide(int treasures, int forests, string floating,
        bool thicket = false)
    {
        var game = new TestGame();
        Place(game, "Forest", forests);
        Place(game, "Gruul Signet");
        if (thicket) Place(game, "Fire-Lit Thicket");
        var made = Treasures(game, treasures);
        game.AddMana(game.Alice, floating);
        return (game, made);
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void APhyrexianCostTheFloatingManaPays_IsListedWithFewStates_OnAWideBoard(int treasures, int forests)
    {
        var (game, _) = Wide(treasures, forests, "RGG");
        using var owned = game;

        var (options, states) = List(game, "{R/P}");

        states.Should().BeLessThan(1_000);
        options.Sources.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void ACostTheFloatingManaPartlyPays_ListsTheTreasuresWithFewStates(int treasures, int forests)
    {
        foreach (var thicket in new[] { false, true })
        {
            var (game, made) = Wide(treasures, forests, "U", thicket);
            using var owned = game;

            var (options, states) = List(game, "{U}{U}");

            states.Should().BeLessThan(1_000);
            options.Sources.Select(s => s.Source).Should().Equal(made);
        }
    }

    [Theory]
    [InlineData("{1}{R/P}", "C")]
    [InlineData("{2}{U}", "C")]
    [InlineData("{1}{B/P}{B/P}", "B")]
    public void OtherPartlyPaidCosts_AreListedWithFewStates(string cost, string floating)
    {
        foreach (var treasures in new[] { 1, 3, 5, 7 })
        foreach (var forests in new[] { 8, 20 })
        {
            var (game, _) = Wide(treasures, forests, floating);
            using var owned = game;

            var (_, states) = List(game, cost);

            states.Should().BeLessThan(1_000, $"{treasures} Treasures, {forests} Forests");
        }
        // The exhaustive list, on a board small enough for it.
        var (small, _) = Wide(3, 2, floating);
        using var closed = small;
        Compare(small, cost);
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(3, 8)]
    [InlineData(5, 8)]
    [InlineData(7, 8)]
    [InlineData(1, 20)]
    [InlineData(7, 20)]
    public void NamingEverySourceTheFloatingManaLeavesIdle_IsRefusedWithinABound(int treasures, int forests)
    {
        var (game, _) = Wide(treasures, forests, "RGG");
        using var owned = game;
        var named = Payment.ManaSources(game.Alice).Cast<ICard>().ToList();

        ManaPaymentResolver.ResetSearchStates();
        var problem = new ManaPaymentResolver(game.Services.Effects)
            .ProblemWith(game.Alice, ManaCost.Parse("{R}"), named, spend: null, exclude: null, "Gut Shot");

        output.WriteLine($"{ManaPaymentResolver.SearchStatesTotal} states, {problem?.Kind}");
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(1_000);
    }

    // A source the list's state limit leaves undecided is left out of the list,
    // and naming it still pays.
    [Fact]
    public void ASourceAQuestionIsCutFor_IsStillPaidWhenNamed()
    {
        using var game = new TestGame();
        var forest = Place(game, "Forest").Single();
        var signet = Place(game, "Gruul Signet").Single();
        var cost = ManaCost.Parse("{R}{G}");
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        resolver.OptionsFor(game.Alice, cost, spend: null, exclude: null, autoAvailable: true)
            .Sources.Select(s => s.Source).Should().Equal(forest, signet);

        var cut = new ManaPaymentResolver(game.Services.Effects) { ListQuestionStates = 1 };
        var listed = cut.OptionsFor(game.Alice, cost, spend: null, exclude: null, autoAvailable: true)
            .Sources.Select(s => s.Source).ToList();

        cut.ListQuestionsCut.Should().BePositive();
        listed.Should().NotContain(signet);
        cut.ProblemWith(game.Alice, cost, [forest, signet], spend: null, exclude: null, "x").Should().BeNull();
    }
}
