using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Services;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Tests.Simulation;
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
        "Forest", "Island", "Mountain", "Swamp", "Plains", "Treasure Token", "Sol Ring", "Gruul Turf", "Karplusan Forest",
        "Gruul Signet", "Dimir Signet", "Prophetic Prism", "Fire-Lit Thicket", "Cavern of Souls", "Mana Confluence",
        "Bleachbone Verge", "Temple of the False God",
    ];

    private static readonly string[] RandomCosts =
    [
        "{R}", "{U}{U}", "{1}{R}", "{2}{U}", "{G}{G}", "{3}", "{W}{U}", "{2}{B}{R}", "{R/G}{R/G}", "{1}{W/U}",
        "{R/P}", "{1}{R/P}", "{1}{B/P}{B/P}", "{G/P}{G/P}",
    ];

    private static ICard Put(TestGame game, string name) => name == "Treasure Token"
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

    // ── Treasures with one- and two-mana outputs (CR 605.1a, 613.1f) ────

    // {T}, Sacrifice this artifact: Add two mana of any one color, for the
    // permanents that match: Goldspan Dragon's grant with another filter.
    private static void GrantTwoMana(TestGame game, ObjectFilter affected)
    {
        var granter = (Permanent)game.Place(game.Alice, "Darksteel Ingot");
        granter.Tap();
        var definition = StaticTapManaGrant.TwoOfAnyColorForTreasures.Granted with { };
        game.Services.Effects.Register(AbilityEffects.PermanentsHave(granter, affected, new GrantedAbility(definition,
            bearer => [.. definition.Outputs.Select(ManaCost.Parse).Select(mana => definition.Plain(bearer,
                bearer.Controller!, mana, ManaRead.GrantedTap(granter, bearer, definition, affected)))])));
    }

    // A Treasure told apart from the others by a type and by a counter.
    private static void Mark(Permanent treasure)
    {
        treasure.AddSubtype(CardSubtype.Clue);
        CountersService.Add(treasure, CounterType.Charge);
    }

    // "some": only the marked Treasures have the grant. "counted": the same by
    // their counters, a read that is not proved to stay. "only": the marked ones
    // have lost their printed ability, so they make two mana and never one.
    private static void Grant(TestGame game, string grant)
    {
        switch (grant)
        {
            case "dragon": game.Place(game.Alice, "Goldspan Dragon"); break;
            case "two dragons": Place(game, "Goldspan Dragon", 2); break;
            case "some": GrantTwoMana(game, ObjectFilter.Is(CardSubtype.Clue) & ObjectFilter.YouControl); break;
            case "counted": GrantTwoMana(game, ObjectFilter.HasCounters() & ObjectFilter.YouControl); break;
            case "only":
                game.Services.Effects.Register(new DefinedStaticEffect(
                    ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardSubtype.Treasure) & ObjectFilter.HasCounters()),
                        new LayerPart.Abilities(new AbilityChange.RemoveAllAbilities())),
                    Layer.Abilities, (Permanent)game.Place(game.Bob, "Grizzly Bears")));
                game.Place(game.Alice, "Goldspan Dragon");
                break;
        }
    }

    private static int Outputs(Permanent treasure, int size) =>
        treasure.Abilities.OfType<IManaAbility>().Count(a => a.ManaGenerated.TotalValue == size);

    [Theory]
    [InlineData("dragon", 5, 5, 5, 5)]
    [InlineData("two dragons", 5, 10, 5, 10)]
    [InlineData("some", 5, 0, 5, 5)]
    [InlineData("counted", 5, 0, 5, 5)]
    [InlineData("only", 5, 5, 0, 5)]
    public void TheGrantsOfTheseBoardsAreWhatTheySay(string grant, int ones, int twos, int markedOnes, int markedTwos)
    {
        using var game = new TestGame();
        var treasures = Treasures(game, 2);
        Mark(treasures[1]);
        Grant(game, grant);

        (Outputs(treasures[0], 1), Outputs(treasures[0], 2)).Should().Be((ones, twos));
        (Outputs(treasures[1], 1), Outputs(treasures[1], 2)).Should().Be((markedOnes, markedTwos));
    }

    [Theory]
    [InlineData("dragon", 11)]
    [InlineData("two dragons", 12)]
    [InlineData("some", 13)]
    [InlineData("counted", 14)]
    [InlineData("only", 15)]
    // A check land beside the grant, its condition met on some boards.
    [InlineData("dragon", 16, true)]
    [InlineData("some", 17, true)]
    [InlineData("talent", 16, true)]
    public async Task OnRandomBoardsWithGrantedTreasures_TheListIsExactlyTheExhaustiveOne(
        string grant, int seed, bool verge = false)
    {
        var random = new System.Random(seed);
        int listed = 0, unlisted = 0;
        for (var board = 0; board < 60; board++)
        {
            using var game = new TestGame(new TestSeat(Life: new[] { 1, 3, 20 }[random.Next(3)]));
            foreach (var treasure in Treasures(game, random.Next(1, 4)))
                if (random.Next(2) == 0) Mark(treasure);
            if (grant == "talent") await Talent(game);
            else Grant(game, grant);
            if (verge) Put(game, "Bleachbone Verge");
            if (verge && random.Next(2) == 0) Put(game, "Swamp");
            game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == "Treasure Token")
                .Should().OnlyContain(t => Outputs(t, 2) > 0 || grant == "some" || grant == "counted");
            Put(game, new[] { "Gruul Signet", "Dimir Signet", "Fire-Lit Thicket" }[random.Next(3)]);
            var others = random.Next(0, 3);
            for (var i = 0; i < others; i++) Put(game, RandomSources[random.Next(RandomSources.Length)]);
            var floating = string.Concat(Enumerable.Range(0, random.Next(4)).Select(_ => "WUBRGC"[random.Next(6)]));
            if (floating.Length > 0) game.AddMana(game.Alice, floating);

            var (yes, no) = Compare(game, RandomCosts[random.Next(RandomCosts.Length)], label: $"{grant} board {board}");
            listed += yes;
            unlisted += no;
        }
        output.WriteLine($"{grant}: listed {listed}, unlisted {unlisted}");
        listed.Should().BeGreaterThan(80);
        unlisted.Should().BeGreaterThan(20);
    }

    // CR 106.6, 107.4h: snow mana, restricted mana and mana with a rider, for a
    // creature spell.
    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    public void OnRandomBoardsForASpell_WithRestrictedAndSnowMana_TheListIsExactlyTheExhaustiveOne(int seed)
    {
        string[] sources = ["Pillar of the Paruns", "Ancient Ziggurat", "Cavern of Souls", "Snow-Covered Forest",
            "Snow-Covered Island", "Treasure Token", "Mana Confluence", "Island", "Gruul Signet", "Fire-Lit Thicket", "Dimir Signet"];
        string[] costs = ["{G}{W}", "{1}{G}", "{2}{R}", "{G/W}{G/W}", "{1}{R/P}", "{G/P}{W}", "{U}{U}", "{S}{G}"];
        var random = new System.Random(seed);
        int listed = 0, unlisted = 0;
        for (var board = 0; board < 250; board++)
        {
            using var game = new TestGame(new TestSeat(Life: new[] { 1, 3, 20 }[random.Next(3)]));
            var count = random.Next(2, 6);
            for (var i = 0; i < count; i++) Put(game, sources[random.Next(sources.Length)]);
            var floating = string.Concat(Enumerable.Range(0, random.Next(3)).Select(_ => "WUBRGC"[random.Next(6)]));
            if (floating.Length > 0) game.AddMana(game.Alice, floating);
            var spell = game.Place(game.Alice, "Qasali Pridemage", Majik.Core.Zones.ZoneType.Hand);

            var (yes, no) = Compare(game, costs[random.Next(costs.Length)],
                ManaSpendContext.ForProspectiveCast(spell, game.Alice), label: $"seed {seed} board {board}");
            listed += yes;
            unlisted += no;
        }
        output.WriteLine($"seed {seed}: listed {listed}, unlisted {unlisted}");
        listed.Should().BeGreaterThan(100);
        unlisted.Should().BeGreaterThan(50);
    }

    // CR 602.5b: an ability whose condition is false, and which nothing on the
    // board can make true, is no way to pay: the land is not listed for it.
    [Theory]
    [InlineData("Bleachbone Verge", "{W}", false)]
    [InlineData("Bleachbone Verge|Swamp", "{W}", true)]
    [InlineData("Temple of the False God", "{2}", false)]
    public void ASourceWhoseConditionIsFalse_IsNotListedForIt(string names, string cost, bool usable)
    {
        using var game = new TestGame();
        var source = Put(game, names.Split('|')[0]);
        foreach (var name in names.Split('|').Skip(1)) Put(game, name);
        Place(game, "Gruul Signet");
        Treasures(game, 2);

        Compare(game, cost);
        List(game, cost).Options.Sources.Any(s => ReferenceEquals(s.Source, source)).Should().Be(usable);
    }

    [Theory]
    // One Signet takes the floating mana while another is paid by the Forest.
    [InlineData("Forest|Gruul Signet|Dimir Signet", "R", "{U}{B}")]
    [InlineData("Forest|Gruul Signet|Dimir Signet", "G", "{2}{U}")]
    [InlineData("Forest|Gruul Signet|Dimir Signet|Izzet Signet", "C", "{U}{U}{R}")]
    // Two filters in a chain.
    [InlineData("Island|Dimir Signet|Fire-Lit Thicket", "U", "{R}{G}")]
    [InlineData("Island|Gruul Signet|Fire-Lit Thicket|Treasure Token", "U", "{R}{G}")]
    // A filter that takes only its colours.
    [InlineData("Fire-Lit Thicket|Island|Treasure Token", "R", "{G}{G}")]
    [InlineData("Fire-Lit Thicket|Island|Treasure Token", "U", "{G}{1}")]
    // Life for {R/P} and for the Confluence: it cannot pay both (CR 119.4).
    [InlineData("Mana Confluence|Gruul Signet|Treasure Token", "", "{R/P}", 2)]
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
        foreach (var name in new[] { "Pillar of the Paruns", "Gruul Signet", "Forest", "Treasure Token" }) Put(game, name);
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
    // CR 613.1f: the grant ends when the Tower or the Altar takes the Dragon.
    [InlineData("Goldspan Dragon|Phyrexian Tower")]
    [InlineData("Goldspan Dragon|Phyrexian Altar")]
    public void ABoardThatCanChange_IsStillSearchedForEachSource(string other)
    {
        using var game = new TestGame();
        foreach (var name in other.Split('|').Concat(["Gruul Signet", "Treasure Token", "Treasure Token"])) Put(game, name);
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

    // ── A check land beside the grant ───────────────

    // The Class at level 2 gives its controller's Treasures the
    // Dragon's ability.
    private static async Task Talent(TestGame game)
    {
        var before = game.Alice.Zones.Battlefield.GetCards().ToHashSet();
        var talent = await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(
            EmbeddedCardRepository.Shared.GetByName("Alchemist's Talent")!.Print, game.Alice));
        await game.ResolveAsync();
        foreach (var token in game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
                     .Where(card => card.IsToken && !before.Contains(card)).ToArray())
            game.Leave(token, Majik.Core.Zones.ZoneType.Graveyard);
        game.AddMana(game.Alice, "1R");
        var bar = talent.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == "{1}{R}: Level 2");
        (await game.ActivateAsync(game.Alice, bar)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // A Treasure sacrificed for mana is no Swamp, whatever mana ability it was
    // given, so the Verge's condition is proved to stay. The counts ascend: a
    // board that is not proved fails on a small one, before a large search.
    // Searching every subset is too slow past three Treasures, so every size is
    // also compared with OnAChain, which is exact and asks the resolver nothing.
    [Theory]
    [InlineData("dragon", false)]
    [InlineData("dragon", true)]
    [InlineData("talent", false)]
    [InlineData("talent", true)]
    public async Task GrantedTreasuresBesideACheckLand_AreListedWithFewStates(string grantor, bool swamp)
    {
        foreach (var treasures in new[] { 1, 3, 5, 7 })
        {
            using var game = new TestGame();
            if (grantor == "talent") await Talent(game);
            else Grant(game, grantor);
            var made = Treasures(game, treasures);
            foreach (var name in new[] { "Dimir Signet", "Island", "Fire-Lit Thicket", "Bleachbone Verge" })
                Put(game, name);
            if (swamp) Put(game, "Swamp");
            Outputs(made[0], 2).Should().Be(5);
            var board = $"{grantor}, {treasures} Treasures, Swamp {swamp}";

            foreach (var color in "WUBRG")
            {
                var cost = $"{{{color}}}";
                var (options, states) = List(game, cost);

                states.Should().BeLessThan(1_000, $"{board}, {cost}");
                options.Sources.Select(s => s.Source.Name).Should()
                    .BeEquivalentTo(OnAChain(color, treasures, swamp), $"{board}, {cost}");
            }
            if (treasures <= 3) Compare(game, "{R}");
        }
    }

    // The sources of that board which some payment of one colored pip uses, from
    // the printed abilities alone. Nothing floats, no source makes mana for
    // nothing but itself except by a tap or its own sacrifice, and each filter's
    // price is one mana, so a payment in which every source helps is a chain: one
    // source without a price, then filters, each paid by the one before it. It
    // holds one Treasure at most, so more Treasures add no other payment.
    private static List<string> OnAChain(char pip, int treasures, bool swamp)
    {
        (string Name, string Takes, string Makes)[] filters =
            [("Dimir Signet", "WUBRGC", "UB"), ("Fire-Lit Thicket", "RG", "RG")];
        List<(string Name, string Makes)> starts =
            [("Island", "U"), ("Fire-Lit Thicket", "C"), ("Bleachbone Verge", swamp ? "BW" : "B")];
        starts.AddRange(Enumerable.Repeat(("Treasure Token", "WUBRG"), treasures));
        if (swamp) starts.Add(("Swamp", "B"));

        var used = new HashSet<string>();
        foreach (var (name, makes) in starts) Follow([name], makes);
        return [.. starts.Select(s => s.Name).Concat(["Dimir Signet"]).Where(used.Contains)];

        void Follow(string[] chain, string makes)
        {
            if (makes.Contains(pip)) used.UnionWith(chain);
            foreach (var filter in filters)
                if (!chain.Contains(filter.Name) && makes.Any(filter.Takes.Contains))
                    Follow([.. chain, filter.Name], filter.Makes);
        }
    }

    // Only activated and mana abilities are known to give no subtype.
    [Theory]
    [InlineData("mana", true)]
    [InlineData("activated", true)]
    [InlineData("changeling", false)]
    [InlineData("mana and changeling", false)]
    [InlineData("static", false)]
    [InlineData("unknown", false)]
    // Another part or another effect that writes them keeps the doubt.
    [InlineData("mana, other abilities lost", false)]
    [InlineData("mana beside changeling", false)]
    [InlineData("mana beside a land type", false)]
    public void AGrantToTheDepartingPermanents_KeepsTheSubtypeInDoubt_UnlessItIsOnlyActivatedOrMana(
        string grant, bool fixedSubtypes)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var treasures = Treasures(game, 2);
        var verge = (Permanent)game.Place(alice, "Bleachbone Verge");
        AbilityDef mana = StaticTapManaGrant.TwoOfAnyColorForTreasures.Granted;
        AbilityDef changeling = new AbilityDef.Keyword("Changeling");
        AbilityDef[] added = grant switch
        {
            "mana" or "mana, other abilities lost" or "mana beside changeling" or "mana beside a land type" => [mana],
            "activated" => [new AbilityDef.Activated("{T}: Draw a card.")],
            "changeling" => [changeling],
            "mana and changeling" => [mana, changeling],
            "static" => [new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,
                new LayerPart.Abilities(AbilityChange.RemoveKeyword("Flying"))))],
            _ => [new AbilityDef.Other("Something.")],
        };
        LayerPart gives = new LayerPart.Abilities(new AbilityChange.AddAbilities([.. added]));
        if (grant == "mana, other abilities lost") Affect(Layer.Abilities, new LayerPart.Abilities(AbilityChange.RemoveAll), gives);
        else Affect(Layer.Abilities, gives);
        if (grant == "mana beside changeling")
            Affect(Layer.Abilities, new LayerPart.Abilities(AbilityChange.Add(changeling)));
        if (grant == "mana beside a land type")
            Affect(Layer.Type, new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Swamp])));
        var swamps = Selector.Permanents(ObjectFilter.Is(CardSubtype.Swamp) & ObjectFilter.YouControl);

        PaymentCharacteristicStability.IsFixed(alice, CharacteristicSet.Subtypes | CharacteristicSet.Controller,
                PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana,
                departures: new HashSet<ICard>(treasures, ReferenceEqualityComparer.Instance),
                selection: (ViewSelector)swamps, reader: verge)
            .Should().Be(fixedSubtypes);

        void Affect(Layer layer, params LayerPart[] parts) => game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardSubtype.Treasure)), parts),
            layer, (Permanent)game.Place(alice, "Darksteel Ingot")));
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
        bool thicket = false, string grant = "none")
    {
        var game = new TestGame();
        Place(game, "Forest", forests);
        Place(game, "Gruul Signet");
        if (thicket) Place(game, "Fire-Lit Thicket");
        var made = Treasures(game, treasures);
        for (var i = 1; i < made.Count && grant == "some"; i += 2) Mark(made[i]);
        Grant(game, grant);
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

    [Theory]
    [InlineData("dragon")]
    [InlineData("two dragons")]
    [InlineData("some")]
    public void GrantedTreasures_KeepEveryBound(string grant)
    {
        foreach (var treasures in new[] { 1, 3, 7 })
        foreach (var forests in new[] { 8, 20 })
        foreach (var (cost, floating, thicket) in new[]
                 {
                     ("{R/P}", "RGG", false), ("{U}{U}", "U", false), ("{U}{U}", "U", true), ("{1}{R/P}", "C", false),
                     ("{2}{U}", "C", false), ("{1}{B/P}{B/P}", "B", false),
                 })
        {
            var (game, made) = Wide(treasures, forests, floating, thicket, grant);
            using var owned = game;
            var board = $"{grant}: {cost} with {treasures} Treasures, {forests} Forests, Thicket {thicket}";
            output.WriteLine(board);

            var (options, states) = List(game, cost);

            states.Should().BeLessThan(1_000, board);
            if (cost == "{R/P}") options.Sources.Should().BeEmpty(board);
            if (cost == "{U}{U}") options.Sources.Select(s => s.Source).Should().Equal(made, board);
        }
        // A filter that is not needed, but that a Treasure can feed; the land's
        // own {C} feeds the other filter to no use.
        foreach (var treasures in new[] { 1, 3, 7 })
        foreach (var (cost, floating) in new[] { ("{R}", ""), ("{2}{B}{R}", "CUG"), ("{1}{R}", "") })
        {
            using var game = new TestGame();
            var made = Treasures(game, treasures);
            if (grant == "some") foreach (var treasure in made.Where((_, i) => i % 2 == 0)) Mark(treasure);
            foreach (var name in new[] { "Dimir Signet", "Fire-Lit Thicket", "Mana Confluence", "Island" }) Put(game, name);
            Grant(game, grant);
            if (floating.Length > 0) game.AddMana(game.Alice, floating);

            var (options, states) = List(game, cost);

            states.Should().BeLessThan(1_000, $"{grant}: {cost} with {treasures} Treasures");
            options.Sources.Select(s => s.Source.Name).Should().Contain("Fire-Lit Thicket").And.Contain("Treasure Token");
        }
        foreach (var treasures in new[] { 1, 3, 7 })
        {
            var (game, _) = Wide(treasures, 8, "RGG", grant: grant);
            using var owned = game;
            ManaPaymentResolver.ResetSearchStates();
            new ManaPaymentResolver(game.Services.Effects).ProblemWith(game.Alice, ManaCost.Parse("{R}"),
                Payment.ManaSources(game.Alice).Cast<ICard>().ToList(), spend: null, exclude: null, "Gut Shot");
            output.WriteLine($"{grant}: naming all with {treasures}: {ManaPaymentResolver.SearchStatesTotal}");
            ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(1_000);
        }
    }

    // A source the list's limit leaves undecided is still offered with a reason.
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
        var options = cut.OptionsFor(game.Alice, cost, spend: null, exclude: null, autoAvailable: true);

        cut.ListQuestionsCut.Should().BePositive();
        options.Sources.Select(s => s.Source).Should().Equal(forest, signet);
        options.AutoPayUnavailable.Should().Be(ManaPaymentResolver.ListIncomplete);
        cut.ProblemWith(game.Alice, cost, [forest, signet], spend: null, exclude: null, "x").Should().BeNull();
    }
}
