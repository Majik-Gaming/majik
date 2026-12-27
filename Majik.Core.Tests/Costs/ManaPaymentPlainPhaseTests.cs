using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5808 — a plain source (tap only, fixed output, nothing another cost
/// chooses) needs no earlier activation, so a payment can always activate the
/// plain ones first (CR 601.2g). The search decides them once, and searches in
/// order only over the others: filters, tap choices, counters, sacrifice
/// costs, repeatable and opaque costs, variable output. States are asserted,
/// never time (#5435). The offer and cast are in PlainSourceManaOfferTests
/// (Majik.Core.Api.Tests).
/// </summary>
public sealed class ManaPaymentPlainPhaseTests(ITestOutputHelper output)
{
    private readonly record struct Answer(bool Ok, SourceChoice Payment, long States, long Ordered)
    {
        public IReadOnlyList<IManaAbility> Steps => Payment.Steps ?? [];
        public int Count => Steps.Count;
        public int LifePaid => Steps.Sum(a => a.ExtraCost is { DamageToController: 0 } price ? price.Life : 0);
        public IEnumerable<string> Names => Steps.Select(a => ((ICard)a.Source).Name);
    }

    private Answer Ask(Func<SourceChoice?> question, string label)
    {
        ManaPaymentResolver.ResetSearchStates();
        var payment = question();
        var answer = new Answer(payment is not null, payment ?? SourceChoice.Empty,
            ManaPaymentResolver.SearchStatesTotal, ManaPaymentResolver.OrderedSearchStatesTotal);
        output.WriteLine($"{label}: {(answer.Ok ? $"yes, {answer.Count} sources" : "no")}, {answer.States} states, {answer.Ordered} ordered, {ManaPaymentResolver.PlainPhaseStatesTotal} plain");
        return answer;
    }

    private Answer Select(TestGame game, Player payer, string cost, ManaSpendContext? spend = null) =>
        Ask(() => new ManaPaymentResolver(game.Services.Effects)
            .TryAutoSelectSources(payer, ManaCost.Parse(cost), out var payment, exclude: null, spend) ? payment : null, cost);

    /// <summary>The selection a player or bot names: sacrifice abilities too.</summary>
    private Answer SelectNaming(TestGame game, Player payer, string cost, ManaSpendContext? spend = null) =>
        Ask(() => new ManaPaymentResolver(game.Services.Effects)
            .TrySelectSourcesAllowing(payer, ManaCost.Parse(cost), a => a.CostSacrificesOrDiscards, out var payment, spend: spend)
            ? payment : null, cost);

    private Answer Pays(TestGame game, Player payer, string cost, IReadOnlyList<ICard> named) =>
        Ask(() => new ManaPaymentResolver(game.Services.Effects).SourcesPay(payer, ManaCost.Parse(cost), named)
            ? SourceChoice.Empty : null, $"named {named.Count}, {cost}");

    /// <summary>sources × |Remainder| × (life slack + 1): as
    /// <see cref="ManaPaymentResourceSearchTests"/> bounds one search.</summary>
    private static long Bound(int sources, string cost, int life = 0)
    {
        var mana = ManaCost.Parse(cost);
        long remainders = (mana.White + 1L) * (mana.Blue + 1) * (mana.Black + 1) * (mana.Red + 1) * (mana.Green + 1)
            * (mana.Colorless + 1) * (mana.PlainGeneric + 1) * (mana.Snow + 1);
        return sources * remainders * (life + 1);
    }

    private static List<Permanent> Place(TestGame game, string name, int count = 1, Player? player = null) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(player ?? game.Alice, name)).ToList();

    private static ICard Custom(TestGame game, Card card, Player? player = null)
    {
        var owner = player ?? game.Alice;
        card.SetController(owner);
        return game.Place(owner, card, ZoneType.Hand);
    }

    /// <summary>The fourteen non-basic lands: the ten original duals and four
    /// shocklands.</summary>
    private static readonly string[] FourteenLands =
    [
        "Tundra", "Underground Sea", "Badlands", "Taiga", "Savannah", "Scrubland", "Volcanic Island", "Bayou",
        "Plateau", "Tropical Island", "Hallowed Fountain", "Watery Grave", "Blood Crypt", "Stomping Ground",
    ];

    // ── Scale: plain lands beside filters ─────────────────────────────────

    // 1 and 2 — CR 601.2g: thirteen mana from a Signet and twelve lands.
    [Theory]
    [InlineData("{12}{U}{B}", false)]
    [InlineData("{11}{U}{B}", true)]
    public void ASignetAndTwelveLands_AreAnsweredWithinTheBound(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().Be(pays);
        if (pays) answer.Count.Should().Be(13);
        answer.States.Should().BeLessThan(1_000).And.BeLessThanOrEqualTo(Bound(13, cost));
    }

    // 3 — fourteen different non-basic lands: no two sources alike.
    [Theory]
    [InlineData("{14}{U}{B}", false)]
    [InlineData("{13}{U}{B}", true)]
    public void ASignetAndFourteenDifferentLands_AreAnsweredWithinTheBound(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        foreach (var land in FourteenLands) Place(game, land);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().Be(pays);
        if (pays) answer.Count.Should().Be(15);
        answer.States.Should().BeLessThan(5_000);
    }

    // 4 — the growth with the number of lands is polynomial (degree at most 3).
    [Fact]
    public void TheStates_GrowPolynomiallyWithTheLands()
    {
        long States(int lands)
        {
            using var game = new TestGame();
            Place(game, "Dimir Signet");
            Place(game, "Taiga", lands);
            var answer = Select(game, game.Alice, $"{{{lands}}}{{U}}{{B}}");
            answer.Ok.Should().BeFalse("a Signet and {0} lands make {1} mana", lands, lands + 1);
            return answer.States;
        }

        var states = new[] { 4, 8, 12, 16 }.ToDictionary(k => k, States);

        states[16].Should().BeLessThanOrEqualTo(8 * states[8]);
        states[12].Should().BeLessThanOrEqualTo(27 * states[4]);
    }

    // 5 — two Signets and a Prismatic Lens.
    [Fact]
    public void TwoSignetsAndALens_AmongTenLands_PayWithEverySource()
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Izzet Signet");
        Place(game, "Prismatic Lens");
        Place(game, "Taiga", 10);

        var answer = Select(game, game.Alice, "{10}{U}{U}{B}");

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(13);
        answer.States.Should().BeLessThan(5_000);
    }

    // ── Filters feeding filters ───────────────────────────────────────────

    // 6 — CR 601.2g, 107.4e: a Taiga pays the Thicket's {R/G}, whose {R} pays
    // the Cairns's {B/R}.
    [Fact]
    public void AFilter_FeedsAFilter_AndThePlanPays()
    {
        using var game = new TestGame();
        Place(game, "Fire-Lit Thicket");
        Place(game, "Graven Cairns");
        Place(game, "Taiga", 8);
        var cost = ManaCost.Parse("{7}{B}{B}{R}");

        var answer = Select(game, game.Alice, "{7}{B}{B}{R}");

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(10);
        answer.States.Should().BeLessThan(5_000);
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, cost, []).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);

        Select(game, game.Alice, "{U}").Ok.Should().BeFalse("everything is tapped");
    }

    // 6, one mana short.
    [Fact]
    public void AFilter_FeedingAFilter_IsRefusedOneManaShort_WithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Fire-Lit Thicket");
        Place(game, "Graven Cairns");
        Place(game, "Taiga", 8);

        var answer = Select(game, game.Alice, "{8}{B}{B}{R}");

        answer.Ok.Should().BeFalse("eight lands and two filters make ten mana");
        answer.States.Should().BeLessThan(5_000);
    }

    // 7 — a filter cannot pay for itself.
    [Fact]
    public void TwoFiltersAlone_CannotStartEachOther()
    {
        using var game = new TestGame();
        Place(game, "Fire-Lit Thicket");
        Place(game, "Graven Cairns");

        Select(game, game.Alice, "{B}{B}").Ok.Should().BeFalse();
    }

    // 8 — an Odyssey filter beside a Signet.
    [Fact]
    public void AnOdysseyFilterAndASignet_AmongTenLands_PayBoth()
    {
        using var game = new TestGame();
        Place(game, "Darkwater Catacombs");
        Place(game, "Dimir Signet");
        Place(game, "Taiga", 10);

        var answer = Select(game, game.Alice, "{8}{U}{U}{B}{B}");

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(12);
        answer.Names.Should().Contain("Darkwater Catacombs").And.Contain("Dimir Signet");
        answer.States.Should().BeLessThan(1_000);
    }

    // ── Filter output for hybrid and Phyrexian ────────────────────────────

    // 9 — CR 107.4e.
    [Theory]
    [InlineData("{5}{U/W}{U/W}", true)]
    [InlineData("{6}{U/W}{U/W}", false)]
    public void AFiltersMana_PaysHybridSymbols(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Sunken Ruins");
        Place(game, "Swamp");
        Place(game, "Taiga", 5);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(1_000);
    }

    // 10 — CR 107.4f, 119.4.
    [Theory]
    [InlineData("{5}{U/P}{U/P}", 0)]
    [InlineData("{6}{U/P}{U/P}", 1)]
    public void AFiltersMana_PaysPhyrexianSymbols_AndLifeOnlyWhenItMust(string cost, int lifePips)
    {
        using var game = new TestGame(new(Life: 3));
        Place(game, "Sunken Ruins");
        Place(game, "Swamp");
        Place(game, "Taiga", 5);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().BeTrue();
        (answer.Payment.PhyrexianLife ?? []).Should().Equal(Enumerable.Repeat(ManaColor.Blue, lifePips));
        answer.States.Should().BeLessThan(1_000);
    }

    // 11 — a named colour stays apart from the other spare mana: only the
    // Mountain's {R} can pay the Cairns's {B/R}.
    [Theory]
    [InlineData("Mountain", true)]
    [InlineData("Plains", false)]
    public void SpareMana_AFilterNames_IsNotLumpedWithTheRest(string feeder, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Graven Cairns");
        Place(game, "Forest", 3);
        Place(game, feeder);
        Place(game, "Plains");

        var answer = Select(game, game.Alice, "{G}{G}{G}{B}{B}");

        answer.Ok.Should().Be(pays);
    }

    // ── The other ordered reasons, beside twelve lands ────────────────────

    // 12 — CR 602.2b: one creature, two Drums. CostComponent.
    [Fact]
    public void ADrumCostsACreature_BesideTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Springleaf Drum", 2);
        Place(game, "Grizzly Bears");
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeFalse("only one Drum has a creature to tap");
        answer.States.Should().BeLessThan(5_000);
    }

    // 13 — Counter.
    [Fact]
    public async Task GemstoneMinesCounters_BesideTwelveLands()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, "Gemstone Mine");
        await game.EnterAsync(game.Alice, "Gemstone Mine");
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(14);
        answer.States.Should().BeLessThan(5_000);
    }

    // 14 — SacrificeOrDiscard.
    [Fact]
    public void PhyrexianTowersSacrifice_BesideTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Phyrexian Tower", 2);
        Place(game, "Grizzly Bears");
        Place(game, "Taiga", 12);

        var answer = SelectNaming(game, game.Alice, "{12}{B}{B}{B}{B}");

        answer.Ok.Should().BeFalse("one creature feeds one Tower");
        answer.States.Should().BeLessThan(5_000);
    }

    // 15 — Mana price and a declared exert.
    [Fact]
    public void ArenaOfGloryExerts_BesideTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Arena of Glory", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{14}{R}");

        answer.Ok.Should().BeFalse("twelve lands and two Arenas make at most fourteen mana");
        answer.States.Should().BeLessThan(5_000);
    }

    [Fact]
    public void SimianSpiritGuidesOpaqueCost_BesideTwelveLands()
    {
        using var game = new TestGame();
        var guide = game.Place(game.Alice, "Simian Spirit Guide", ZoneType.Hand);
        var lands = Place(game, "Forest", 12);
        var cost = ManaCost.Parse("{12}{R}");
        var search = PaymentContext.For(game.Alice).Search;
        var options = lands.Cast<ICard>().Append(guide)
            .Select(card => search.ManualAbilities(game.Alice, card, null, cost)).ToArray();

        ManaPaymentState.ReasonFor(options[^1].Single()).Should().Be(OrderedReason.Opaque);
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        var payment = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);

        payment.Should().NotBeNull().And.HaveCount(13);
        (ManaPaymentResolver.OrderedSearchStatesTotal - before).Should().BeLessThan(1_500);
    }

    // 16 — Repeatable. The Elves pay Heritage Druid's cost, so they are not plain.
    [Fact]
    public void HeritageDruidAndElves_BesideTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Heritage Druid");
        Place(game, "Elvish Mystic", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeFalse("no source makes blue");
        answer.States.Should().BeLessThan(5_000);
    }

    // 17 — ReadsPaymentState.
    [Fact]
    public void ReflectingPool_BesideAConfluenceAndTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Reflecting Pool");
        Place(game, "Mana Confluence");
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(14);
        answer.States.Should().BeLessThan(5_000);
    }

    // 18 — variable output.
    [Fact]
    public void CabalCoffers_BesideAConfluenceAndTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Cabal Coffers");
        Place(game, "Swamp");
        Place(game, "Mana Confluence");
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeFalse("only the Confluence makes blue");
        answer.States.Should().BeLessThan(5_000);
    }

    // 19 — a repeated source.
    [Fact]
    public void PhyrexianAltarNamedTwice_BesideTwelveLands()
    {
        using var game = new TestGame();
        var altar = Place(game, "Phyrexian Altar")[0];
        Place(game, "Grizzly Bears", 2);
        var lands = Place(game, "Taiga", 12);
        var named = new ICard[] { altar, altar }.Concat(lands).ToList();

        var answer = Pays(game, game.Alice, "{12}{U}{U}", named);

        answer.Ok.Should().BeTrue();
        answer.States.Should().BeLessThan(5_000);
    }

    // A source used again and again takes its price again and again, so the
    // spare mana the plain lands may leave is not capped at one price each
    // (CR 602.2, 605.3a: a {2} paid five times takes ten lands).
    [Fact]
    public void ARepeatableSource_IsFedByAsManyLandsAsItTakes()
    {
        using var game = new TestGame();
        // "{2}: Add {U}."
        var prism = game.Place(game.Alice, new Artifact("Test prism", "{2}"));
        prism.AddAbility(new ManaAbility(prism, game.Alice, ManaCost.Parse("{U}"), ManaRead.Cost(() => true),
            ManaAbilityCosts.PayMana(ManaCost.Parse("{2}")), tapsAsCost: false));
        Place(game, "Taiga", 10);

        var answer = Select(game, game.Alice, "{U}{U}{U}{U}{U}");

        answer.Ok.Should().BeTrue("ten lands pay Prismite's {2} five times");
        answer.States.Should().BeLessThan(5_000);
    }

    // 20 — a tap choice of the spell (a creature).
    [Fact]
    public void ASpellsTapChoice_BesideTwelveLands()
    {
        using var game = new TestGame(new(Life: 1));
        Place(game, "Mana Confluence", 2);
        Place(game, "Grizzly Bears");
        Place(game, "Taiga", 12);
        var spell = Custom(game, new Instant("Test instant", "{12}{U}{U}"));
        var spend = ManaSpendContext.ForProspectiveCast(spell, game.Alice)
            .Reserving([new TapUntappedArtifactsOrCreaturesCost(1)], game.Alice);

        var answer = Select(game, game.Alice, "{12}{U}{U}", spend);

        answer.Ok.Should().BeFalse("one life pays for one Confluence");
        answer.States.Should().BeLessThan(5_000);
    }

    // 20 — a tap choice that names lands keeps them in order, so one is left.
    [Theory]
    [InlineData("{3}{U}", true)]
    [InlineData("{4}{U}", false)]
    public void ASpellsTapOfALand_LeavesThatLandUntapped(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Mana Confluence");
        var taigas = Place(game, "Taiga", 4);
        var spell = Custom(game, new Instant("Test instant", cost));
        var spend = ManaSpendContext.ForProspectiveCast(spell, game.Alice)
            .Reserving([new TapUntappedPermanentsCost(1, PermanentNoun.Parse("land")!)], game.Alice);

        var answer = Select(game, game.Alice, cost, spend);

        answer.Ok.Should().Be(pays);
        if (pays) answer.Steps.Count(a => taigas.Contains((Permanent)a.Source)).Should().BeLessThan(4);
    }

    // 21 — an object cost of the spell.
    [Fact]
    public void ASpellsSacrifice_BesideTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Mana Confluence", 2);
        Place(game, "Lotus Petal");
        Place(game, "Grizzly Bears");
        Place(game, "Taiga", 12);
        var spell = Custom(game, new Instant("Test instant", "{13}{U}{U}"));
        var spend = ManaSpendContext.ForProspectiveCast(spell, game.Alice)
            .Reserving([new SacrificeACreatureAdditionalCost()], game.Alice);

        var answer = SelectNaming(game, game.Alice, "{13}{U}{U}", spend);

        answer.Ok.Should().BeTrue("a Petal, two Confluences and twelve lands make fifteen");
        answer.Count.Should().Be(15);
        answer.States.Should().BeLessThan(5_000);
    }

    // 22 — lands the spell may sacrifice keep their place in the search; a
    // tapped land can still be sacrificed (CR 601.2h).
    [Fact]
    public void ASpellThatSacrificesALand_CanStillTapItForMana()
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Taiga", 12);
        var spell = Custom(game, new Artifact("Test artifact", "{11}{U}{B}"));
        var spend = ManaSpendContext.ForProspectiveCast(spell, game.Alice)
            .Reserving([new SacrificeALandAdditionalCost()], game.Alice);

        var answer = Select(game, game.Alice, "{11}{U}{B}", spend);

        answer.Ok.Should().BeTrue();
        answer.Count.Should().Be(13);
    }

    // ── Rules edges ───────────────────────────────────────────────────────

    // 23 — CR 107.4h: {S} is paid with snow mana.
    [Fact]
    public void SnowSymbols_ArePaidWithSnowLands_BesideASignet()
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        var snow = Place(game, "Snow-Covered Island", 4);
        Place(game, "Taiga", 6);
        var cost = ManaCost.Parse("{S}{S}{6}{B}");

        var answer = Select(game, game.Alice, "{S}{S}{6}{B}");

        answer.Ok.Should().BeTrue();
        answer.Steps.Count(a => snow.Contains((Permanent)a.Source)).Should().BeGreaterThanOrEqualTo(2);
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, cost, []).Should().BeTrue();
    }

    // 24 — CR 106.6: mana restricted to multicoloured spells.
    [Theory]
    [InlineData("{11}{U}", false)]
    [InlineData("{10}{U}{B}", true)]
    public void RestrictedMana_PaysOnlyWhatItMay_BesideASignet(string cost, bool pays)
    {
        using var game = new TestGame();
        Place(game, "Pillar of the Paruns");
        Place(game, "Dimir Signet");
        Place(game, "Taiga", 10);
        var spell = Custom(game, new Instant("Test instant", cost));
        var spend = ManaSpendContext.ForProspectiveCast(spell, game.Alice);

        var answer = Select(game, game.Alice, cost, spend);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(5_000);
    }

    // 25 — CR 119.4: the last life is not auto-paid.
    [Fact]
    public void APersonsLastLife_IsNotAutoPaid_BesideASignet()
    {
        using var game = new TestGame(new(Life: 1));
        game.Alice.AutoPayKeepsLastLife = true;
        Place(game, "Dimir Signet");
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 10);
        var cost = ManaCost.Parse("{10}{U}{B}");

        var answer = Select(game, game.Alice, "{10}{U}{B}");

        answer.Ok.Should().BeFalse();
        new ManaPaymentResolver(game.Services.Effects).AutoPayDeclinesOnlyForLastLife(game.Alice, cost).Should().BeTrue();
    }

    // 26 — the manual offer: naming sources is judged within the bound
    // (CR 601.2g).
    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    public void NamingASignetAndLands_IsJudgedWithinTheBound(int lands)
    {
        using var game = new TestGame();
        var named = Place(game, "Dimir Signet").Concat(Place(game, "Taiga", lands)).Cast<ICard>().ToList();

        ManaPaymentResolver.ResetSearchStates();
        var problem = new ManaPaymentResolver(game.Services.Effects).ProblemWith(game.Alice,
            ManaCost.Parse("{11}{U}{B}"), named, spend: null, exclude: null, "the spell");
        var states = ManaPaymentResolver.SearchStatesTotal;

        output.WriteLine($"named 1 + {lands}: {problem?.Kind.ToString() ?? "accepted"}, {states} states");
        states.Should().BeLessThan(5_000);
        if (lands == 12) problem.Should().BeNull();
    }

    // 26 — with the same verdict as the search over every source, on a board
    // small enough for it.
    [Theory]
    [InlineData(5, "{5}{U}{B}")]
    [InlineData(6, "{5}{U}{B}")]
    [InlineData(7, "{5}{U}{B}")]
    public void NamingASignetAndLands_IsJudgedAsBefore(int lands, string cost)
    {
        using var game = new TestGame();
        var named = Place(game, "Dimir Signet").Concat(Place(game, "Taiga", lands)).Cast<ICard>().ToList();
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        ManaPaymentProblemKind? Judge() => resolver.ProblemWith(game.Alice, ManaCost.Parse(cost), named,
            spend: null, exclude: null, "the spell")?.Kind;

        var now = Judge();

        using (ManaPaymentResolver.WithoutPlainPhase()) Judge().Should().Be(now);
    }

    // 26 — the prompt's list is the same on a board small enough to compare.
    [Theory]
    [InlineData("{2}{U}{B}")]
    [InlineData("{U}{B}")]
    [InlineData("{6}{U}")]
    public void TheManualList_IsTheSameAsBefore(string cost)
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Taiga", 2);
        Place(game, "Island");
        Place(game, "Forest");
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        IEnumerable<ICard> Listed() => resolver.OptionsFor(game.Alice, ManaCost.Parse(cost), spend: null, exclude: null,
            autoAvailable: false).Sources.Select(s => s.Source).ToList();

        var listed = Listed();

        using (ManaPaymentResolver.WithoutPlainPhase())
            listed.Should().BeEquivalentTo(Listed());
    }

    // 27 — every named source is used.
    [Theory]
    [InlineData(11, "{11}{U}{B}", false)]
    [InlineData(12, "{11}{U}{B}", true)]
    public void NamedSources_AreAllUsed_WithinTheBound(int lands, string cost, bool pays)
    {
        using var game = new TestGame();
        var named = Place(game, "Dimir Signet").Concat(Place(game, "Taiga", lands)).Cast<ICard>().ToList();

        var answer = Pays(game, game.Alice, cost, named);

        answer.Ok.Should().Be(pays);
        answer.States.Should().BeLessThan(5_000);
    }

    // 27 — with the same verdict as the search over every source.
    [Theory]
    [InlineData(5, "{5}{U}{B}")]
    [InlineData(6, "{5}{U}{B}")]
    [InlineData(7, "{5}{U}{B}")]
    public void NamedSources_AreAllUsed_WithTheSameVerdictAsBefore(int lands, string cost)
    {
        using var game = new TestGame();
        var named = Place(game, "Dimir Signet").Concat(Place(game, "Taiga", lands)).Cast<ICard>().ToList();
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        bool Pay() => resolver.SourcesPay(game.Alice, ManaCost.Parse(cost), named);

        var now = Pay();

        using (ManaPaymentResolver.WithoutPlainPhase()) Pay().Should().Be(now);
    }

    // ── Three seats and the bots' path ───────────────────────

    // 29 — CR 601.2g: only the payer's sources are searched.
    [Fact]
    public async Task AtThreeSeats_EachPlayerPaysFromTheirOwnSources()
    {
        using var game = new TestGame(carol: new());
        var boards = new[] { game.Alice, game.Bob, game.Carol }.ToDictionary(
            p => p, p => Place(game, "Dimir Signet", 1, p).Concat(Place(game, "Taiga", 12, p)).ToList());

        Select(game, game.Carol, "{12}{U}{B}").States.Should().BeLessThan(1_000);

        game.SetTurn(game.Bob);
        var spell = Custom(game, new Artifact("Test artifact", "{11}{U}{B}"), game.Bob);
        (await game.CastAsync(game.Bob, spell)).Should().BeTrue();
        boards[game.Bob].Should().OnlyContain(p => p.IsTapped);
        boards[game.Alice].Concat(boards[game.Carol]).Should().OnlyContain(p => !p.IsTapped);

        // CR 800.4a — a player leaves; the next question still answers.
        using (game.Game.EnterScope()) _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        game.Alice.HasLost.Should().BeTrue();
        var carol = Select(game, game.Carol, "{11}{U}{B}");
        carol.Ok.Should().BeTrue();
        carol.States.Should().BeLessThan(1_000);
    }

    // 31 — the bots' payment path: they may name a Treasure.
    [Fact]
    public void TheBotsPath_WithATreasure_IsAnsweredWithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Dimir Signet");
        Place(game, "Taiga", 12);
        Permanent treasure;
        using (game.Game.EnterScope())
            treasure = Majik.Core.Primitives.Fx.CreateTreasure(game.Alice, game.Services.Zones);
        var cost = ManaCost.Parse("{12}{U}{B}");
        var resolver = new ManaPaymentResolver(game.Services.Effects);

        var named = SelectNaming(game, game.Alice, "{12}{U}{B}");

        named.Ok.Should().BeTrue("the Treasure is the fourteenth mana");
        named.Payment.Sources.Should().Contain(treasure);
        named.States.Should().BeLessThan(5_000);

        ManaPaymentResolver.ResetSearchStates();
        resolver.CanAutoPay(game.Alice, cost).Should().BeFalse("auto-pay sacrifices nothing");
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThan(5_000);

        ManaPaymentResolver.ResetSearchStates();
        resolver.SourcesPay(game.Alice, cost, named.Payment.Sources).Should().BeTrue();
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThan(5_000);

        ManaPaymentResolver.ResetSearchStates();
        new ManaAvailability(resolver.Context(game.Alice))
            .CanPayWithAnySource(cost, ManaSpendContext.None).Should().Be(ManaAffordability.Payable);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThan(5_000);
    }
}
