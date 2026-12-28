using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// CR 601.2g — keeping creatures untapped changes which sources pay and nothing else: on random boards the same
/// costs are paid and refused, no dearer (#4075), with as much mana that affects the spell (#4384) and as many
/// untapped sources of each color.
/// </summary>
public sealed class ManaPaymentKeptCreaturesTests(ITestOutputHelper output)
{
    private const int PreferenceStates = 512;

    private static readonly string[] Lands =
    [
        "Forest", "Island", "Mountain", "Plains", "Wastes", "Karplusan Forest", "Taiga", "Mana Confluence", "City of Brass",
        "Ancient Tomb", "Cavern of Souls", "Ancient Ziggurat", "Gruul Turf", "Snow-Covered Forest",
    ];

    private static readonly string[] Creatures =
    [
        "Llanowar Elves", "Birds of Paradise", "Palladium Myr", "Overgrown Battlement", "Delighted Halfling", "Spore Crawler",
        "Elvish Archdruid", "Priest of Titania", "Whisperer of the Wilds", "Grizzly Bears",
    ];

    private static readonly string[] Others =
    [
        "Sol Ring", "Gruul Signet", "Boros Signet", "Treasure", "Brightcap Badger // Fungus Frolic", "Citanul Hierophants",
        "Cryptolith Rite",
    ];

    private static readonly string[] Costs =
    [
        "{G}", "{1}", "{2}", "{1}{G}", "{G}{G}", "{2}{U}", "{3}", "{W}{U}", "{4}{G}", "{2}{B}{R}", "{R/G}{R/G}", "{6}", "{5}{G}{G}",
        "{C}{C}", "{2}{S}", "{1}{G/P}", "{9}",
    ];

    private static TestGame Board(int seed, int sources, out ManaCost cost, out ManaSpendContext spend)
    {
        var random = new System.Random(seed);
        var game = new TestGame(seed: seed);
        var you = game.Alice;
        for (var i = 0; i < sources; i++)
        {
            var kind = random.Next(10);
            var name = kind < 4 ? Lands[random.Next(Lands.Length)]
                : kind < 8 ? Creatures[random.Next(Creatures.Length)] : Others[random.Next(Others.Length)];
            if (name == "Treasure") TokenFactory.CreateTreasure(you, game.Services.Zones);
            else if (name is "Cryptolith Rite" or "Citanul Hierophants" || name.StartsWith("Brightcap", StringComparison.Ordinal))
                (game.Enter(you, name) as Permanent)?.ClearSummoningSickness();
            else
            {
                var permanent = game.Place(you, name) as Permanent;
                if (random.Next(8) != 0) permanent?.ClearSummoningSickness();
            }
        }
        cost = ManaCost.Parse(Costs[random.Next(Costs.Length)]);
        spend = random.Next(3) == 0
            ? ManaSpendContext.ForProspectiveCast(game.Place(you, "Grizzly Bears", Majik.Core.Zones.ZoneType.Hand), you)
            : ManaSpendContext.None;
        if (random.Next(4) == 0) game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        else game.SetTurn(you);
        return game;
    }

    [Theory]
    [InlineData(71000, 3, 400)]
    [InlineData(72000, 6, 400)]
    [InlineData(73000, 9, 300)]
    [InlineData(74000, 13, 150)]
    public void OnRandomBoards_OnlyTheSourcesTappedChange(int first, int sources, int boards)
    {
        const int cap = 40_000;
        int paid = 0, refused = 0, changed = 0, capped = 0, over = 0;
        long before = 0, after = 0, worst = 0;
        for (var seed = first; seed < first + boards; seed++)
        {
            using var game = Board(seed, sources, out var cost, out var spend);
            var you = game.Alice;
            var search = PaymentContext.For(you).Search;
            var board = $"seed {seed} {cost}{(spend.Spell is null ? "" : " for a creature spell")}: "
                + string.Join(", ", you.Zones.Battlefield.GetCards().Select(card => card.Name));
            var bot = seed % 3 == 0;

            using var limit = ManaPaymentResolver.WithStateCap(cap);
            ManaPaymentResolver.ResetSearchStates();
            var was = Select(search, you, cost, spend, bot, keep: false);
            var without = ManaPaymentResolver.SearchStatesTotal;
            ManaPaymentResolver.ResetSearchStates();
            var now = Select(search, you, cost, spend, bot, keep: true);
            var with = ManaPaymentResolver.SearchStatesTotal;
            if (with >= cap) { capped++; continue; }
            before += without;
            after += with;
            worst = Math.Max(worst, with);

            (now is null).Should().Be(was is null, board);
            if (now is null || was is null) { refused++; continue; }
            paid++;
            if (!now.Sources.SequenceEqual(was.Sources)) changed++;
            // A selection found in more states than the preference may cost stands as it was.
            if (!bot && without > PreferenceStates && cost.PhyrexianPips.Count == 0)
            {
                over++;
                now.Sources.Should().Equal(was.Sources, board);
                with.Should().Be(without, board);
            }

            var context = PaymentContext.For(you);
            var total = TotalCost.OfMana(cost, spend);
            Payment.Validate(total, Payment.PlanFrom(total, context, now.Sources), context).Problem.Should().BeNull(board);
            if (now.Steps is not { } steps || was.Steps is not { } old) continue;
            // The prompt's notes are about the payment that is made (#4075).
            search.AutoPayCosts(you, cost, spend, exclude: null).Should().HaveCount(Prices(steps).Count, board);
            Prices(steps).Zip(Prices(old)).All(pair => pair.First <= pair.Second).Should().BeTrue(board);
            Prices(steps).Count.Should().BeLessThanOrEqualTo(Prices(old).Count, board);
            steps.Count(a => a.CostSacrificesOrDiscards).Should().BeLessThanOrEqualTo(old.Count(a => a.CostSacrificesOrDiscards), board);
            Riders(steps, spend).Should().BeGreaterThanOrEqualTo(Riders(old, spend), board);
            foreach (var color in new[] { ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green })
                Left(you, context, steps, color).Should().BeGreaterThanOrEqualTo(Left(you, context, old, color), $"{color}: {board}");
            var second = ManaSpendContext.ForProspectiveCast(game.Place(you, "Grizzly Bears", Majik.Core.Zones.ZoneType.Hand), you);
            var (then, still) = (SecondCosts(search, you, old, second), SecondCosts(search, you, steps, second));
            then.Except(still).Should().BeEmpty($"a second cost payable before is payable now: {board}; "
                + $"{string.Join("/", was.Sources.Select(c => c.Name))} -> {string.Join("/", now.Sources.Select(c => c.Name))}");
            Tapped(search, you, steps).CompareTo(Tapped(search, you, old)).Should().BeLessThanOrEqualTo(0, board);
        }
        output.WriteLine($"{sources} sources: paid {paid}, refused {refused}, other sources on {changed}, over the cap {capped}, past the preference {over}, "
            + $"states {before} -> {after}, most for one question {worst}");
        paid.Should().BeGreaterThan(boards / 3);
        refused.Should().BeGreaterThan(boards / 100);
        changed.Should().BeGreaterThan(boards / 100);
        capped.Should().Be(0);
        if (sources == 13) over.Should().BeGreaterThan(0);
    }

    private static SourceChoice? Select(ManaPaymentResolver search, Player you, ManaCost cost, ManaSpendContext spend, bool bot,
        bool keep)
    {
        SourceChoice selected;
        if (bot)
        {
            if (!keep)
                return search.TrySelectSourcesAllowing(you, cost, BotManaPolicy.MadeToBeSpent, out selected, spend: spend) ? selected : null;
            return search.SelectSourcesAllowing(you, cost, BotManaPolicy.MadeToBeSpent, spend: spend) is { } named
                ? new SourceChoice(named) : null;
        }
        var found = keep
            ? search.TryAutoSelectSources(you, cost, SourceChoice.Empty, out selected, exclude: null, spend)
            : search.TryAutoSelectSources(you, cost, out selected, exclude: null, spend);
        return found ? selected : null;
    }

    // A creature that makes two mana of any one color makes as much of {W} or {U} as a Plains and an Island, but not {W}{U}.
    [Fact]
    public void TwoColorsOfOneSourceAreNotTwoSources()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var sage = game.Place(you, new Creature("Sage", "{2}", 1, 1));
        foreach (var mana in new[] { "{W}{W}", "{U}{U}", "{B}{B}", "{R}{R}", "{G}{G}" })
            sage.AddAbility(new ManaAbility(sage, you, ManaCost.Parse(mana)));
        sage.ClearSummoningSickness();
        game.Place(you, "Plains");
        game.Place(you, "Island");
        game.SetTurn(you);

        PaymentContext.For(you).Search.TryAutoSelectSources(you, ManaCost.Parse("{2}"), SourceChoice.Empty, out var paid,
            exclude: null, ManaSpendContext.None).Should().BeTrue();

        paid.Sources.Should().Equal(sage);
    }

    // Two sources of {R} cost one damage each: the note names the one that pays beside the Wastes.
    [Fact]
    public void TheCostNotesNameTheSourceThatPays()
    {
        using var game = new TestGame();
        var you = game.Alice;
        foreach (var name in new[] { "Llanowar Elves", "Battlefield Forge", "Karplusan Forest", "Wastes" })
            ((Permanent)game.Place(you, name)).ClearSummoningSickness();
        game.SetTurn(you);
        var search = PaymentContext.For(you).Search;
        var cost = ManaCost.Parse("{1}{R}");

        search.TryAutoSelectSources(you, cost, SourceChoice.Empty, out var paid, exclude: null, ManaSpendContext.None).Should().BeTrue();

        paid.Sources.Select(source => source.Name).Should().BeEquivalentTo("Karplusan Forest", "Wastes");
        search.AutoPayCosts(you, cost, ManaSpendContext.None, exclude: null).Should().ContainSingle()
            .Which.Should().Contain("Karplusan Forest");
    }

    // CR 508.1a, 509.1a, 702.3b, 702.10b — what a creature could still do, in the states a payment is made in.
    [Fact]
    public void ARankSaysWhatTheCreatureCouldStillDo()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var search = PaymentContext.For(you).Search;
        Permanent Ready(string name)
        {
            var permanent = (Permanent)game.Place(you, name);
            permanent.ClearSummoningSickness();
            return permanent;
        }
        var (forest, elves, wall) = (Ready("Forest"), Ready("Llanowar Elves"), Ready("Overgrown Battlement"));
        var hasty = (Permanent)game.Enter(you, "Raging Goblin");
        var arrived = (Permanent)game.Enter(you, "Grizzly Bears");
        var bound = Ready("Llanowar Elves");
        ((Permanent)game.Enter(you, "Bound in Gold")).AttachTo(bound);
        int[] Ranks() => new[] { forest, elves, wall, hasty, arrived, bound }.Select(p => search.CreatureRank(p, you)).ToArray();

        game.SetTurn(you);
        Ranks().Should().Equal(0, 3, 2, 3, 2, 1);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        Ranks().Should().Equal(0, 2, 2, 2, 2, 1);
        game.SetTurn(you, StepStateType.PostCombatMain);
        game.Services.TurnState.RecordAttackersDeclared(1);
        Ranks().Should().Equal(0, 2, 2, 2, 2, 1);
    }

    private static readonly ManaCost[] Later = new[]
    {
        "{1}", "{2}", "{3}", "{4}", "{5}", "{W}", "{U}", "{B}", "{R}", "{G}", "{W}{U}", "{R}{G}", "{G}{G}", "{R}{R}", "{B}{G}", "{1}{G}",
        "{2}{G}", "{1}{R}{G}", "{2}{U}", "{W}{U}{B}", "{3}{R}",
    }.Select(ManaCost.Parse).ToArray();

    // What the untapped sources still pay after the payment, asked of the search itself.
    private static List<string> SecondCosts(ManaPaymentResolver search, Player you, IReadOnlyList<IManaAbility> steps,
        ManaSpendContext creature)
    {
        var used = steps.Select(a => a.Source).OfType<Permanent>().Distinct().Where(p => !p.IsTapped).ToList();
        foreach (var source in used) source.Tap();
        var payable = Later.Where(later => search.CanAutoPay(you, later, spend: ManaSpendContext.None)).Select(later => later.ToBraceString())
            .Concat(Later.Where(later => search.CanAutoPay(you, later, spend: creature)).Select(later => $"{later.ToBraceString()} creature"))
            .ToList();
        foreach (var source in used) source.Untap();
        return payable;
    }

    private static List<int> Prices(IEnumerable<IManaAbility> steps) =>
        steps.Where(a => !ManaPaymentResolver.CostsNothing(a)).Select(ManaPaymentResolver.CostRank).OrderByDescending(rank => rank).ToList();

    private static int Riders(IEnumerable<IManaAbility> steps, ManaSpendContext spend) =>
        spend.Spell is null ? 0 : steps.Count(a => ProjectedManaAbility.UnitsOf(a).Any(u => u.Rider?.AppliesTo(spend.Spell) == true));

    private static int Left(Player you, PaymentContext context, IReadOnlyList<IManaAbility> steps, ManaColor color) =>
        you.Zones.Battlefield.GetCards().Count(card => card is Permanent { IsTapped: false } permanent
            && (!permanent.IsEffectivelyCreature() || !permanent.HasSummoningSickness)
            && !steps.Any(a => ReferenceEquals(a.Source, card))
            && Payment.AbilitiesOf(card, context.Layers).SelectMany(a => ProjectedManaAbility.For(a, null))
                .Any(a => ProjectedManaAbility.UnitsOf(a).Any(u => u.Color == color && u.Restriction is null)));

    private static (int, int, int) Tapped(ManaPaymentResolver search, Player you, IReadOnlyList<IManaAbility> steps)
    {
        var ranks = steps.Select(a => (ICard)a.Source).Distinct().Select(card => search.CreatureRank(card, you)).ToList();
        return (ranks.Count(rank => rank == 3), ranks.Count(rank => rank == 2), ranks.Count(rank => rank == 1));
    }
}
