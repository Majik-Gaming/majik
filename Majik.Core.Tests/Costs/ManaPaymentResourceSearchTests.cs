using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5798 — mana abilities whose only price is life, damage to you or energy are
/// searched with the plain sources, under a life and energy budget: their order
/// does not matter (CR 601.2g). A question about them never enters the ordered
/// search, and its states are bounded by the board's size times the cost, never
/// by the subsets of the other sources.
/// </summary>
public sealed class ManaPaymentResourceSearchTests(ITestOutputHelper output)
{
    private readonly record struct Answer(bool Ok, SourceChoice Payment, long States, long Ordered)
    {
        public IReadOnlyList<IManaAbility> Steps => Payment.Steps ?? [];
        public int LifePaid => Steps.Sum(a => a.ExtraCost is { DamageToController: 0 } price ? price.Life : 0);
        public int Damage => Steps.Sum(a => a.ExtraCost?.DamageToController ?? 0);
        public int Energy => Steps.Sum(a => a.ExtraCost?.Energy ?? 0);
        public IEnumerable<string> Names => Steps.Select(a => ((ICard)a.Source).Name);
    }

    private Answer Select(TestGame game, Player payer, ManaCost cost)
    {
        ManaPaymentResolver.ResetSearchStates();
        var ok = new ManaPaymentResolver(game.Services.Effects).TryAutoSelectSources(payer, cost, out var payment);
        var answer = new Answer(ok, payment, ManaPaymentResolver.SearchStatesTotal, ManaPaymentResolver.OrderedSearchStatesTotal);
        output.WriteLine($"{cost.ToBraceString()}: {(ok ? "yes" : "no")}, {answer.States} states, {answer.Ordered} ordered");
        return answer;
    }

    private Answer Select(TestGame game, Player payer, string cost) => Select(game, payer, ManaCost.Parse(cost));

    /// <summary>B — sources × |Remainder| × (life slack + 1) × (energy slack + 1):
    /// the states one search may visit.</summary>
    private static long Bound(int sources, string cost, int life = 0, int energy = 0)
    {
        var mana = ManaCost.Parse(cost);
        long remainders = (mana.White + 1L) * (mana.Blue + 1) * (mana.Black + 1) * (mana.Red + 1) * (mana.Green + 1)
            * (mana.Colorless + 1) * (mana.PlainGeneric + 1) * (mana.Snow + 1);
        return sources * remainders * (life + 1) * (energy + 1);
    }

    private static List<Permanent> Place(TestGame game, string name, int count, Player? player = null) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(player ?? game.Alice, name)).ToList();

    /// <summary>A land that makes <paramref name="mana"/> for 1 life.</summary>
    private static Land LifeLand(TestGame game, string mana, string name = "Life land", bool snow = false,
        SpendRestriction? restriction = null)
    {
        var land = new Land(name);
        if (snow) land.AddSupertype(CardSupertype.Snow);
        land.SetOwner(game.Alice);
        land.SetController(game.Alice);
        var ability = new ManaAbility(land, game.Alice, ManaCost.Parse(mana), canActivateCheck: null,
            additionalCostPayer: ManaAbilityCosts.PayLife(1));
        if (restriction is not null) ability.RestrictSpending(restriction);
        land.AddAbility(ability);
        game.Place(game.Alice, land);
        return land;
    }

    // ── Scale and unpayable ───────────────────────────────────────────────

    // 1 — CR 118.3, 119.4.
    [Fact]
    public void TwoLifeSourcesAmongTwelveLands_WithOneLife_AreRefusedWithinTheBound()
    {
        using var game = new TestGame(new(Life: 1));
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeFalse("{U}{U} needs both Confluences, so 2 life");
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(14, "{12}{U}{U}", life: 1));
        ManaPaymentResolver.ResetSearchStates();
        new ManaPaymentResolver().CanAfford(game.Alice, ManaCost.Parse("{12}{U}{U}")).Should().BeFalse();
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
    }

    // 2 — 1, 10 and 100 sources.
    [Theory]
    [InlineData(1, 0, 0, "{U}")]
    [InlineData(2, 8, 1, "{8}{U}{U}")]
    [InlineData(2, 98, 1, "{98}{U}{U}")]
    [InlineData(2, 98, 1, "{2}{U}{U}")]
    public void UnpayableLifeCosts_AreRefusedWithinTheBound_AtAnyBoardSize(int confluences, int taigas, int life, string cost)
    {
        using var game = new TestGame(new(Life: life));
        Place(game, "Mana Confluence", confluences);
        Place(game, "Taiga", taigas);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().BeFalse();
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(confluences + taigas, cost, life));
    }

    // 4 — CR 107.14.
    [Fact]
    public void TwoEnergySources_WithOneEnergy_AreRefusedWithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Aether Hub", 2);
        Place(game, "Taiga", 12);
        game.Alice.GainEnergy(1);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeFalse("only one coloured mana can be paid for with one {E}");
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(14, "{12}{U}{U}", energy: 1));
    }

    // 5 — a filter sends what the plain search cannot pay to the ordered one,
    // which a life budget that cannot fund the cost never enters.
    [Fact]
    public void WithAFilterPresent_AnUnfundableLifeBudget_NeverEntersTheOrderedSearch()
    {
        using var game = new TestGame(new(Life: 1));
        Place(game, "Izzet Signet", 1);
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}{U}");

        answer.Ok.Should().BeFalse("the Signet makes one {U} and one life pays for one Confluence");
        answer.Ordered.Should().Be(0);
    }

    // ── A payment that exists only through one exact assignment ───────────

    // 6
    [Fact]
    public void BothLifeSources_PayTheTwoColouredPips_AmongTwelveLands()
    {
        using var game = new TestGame(new(Life: 2));
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeTrue();
        answer.Payment.Sources.Should().HaveCount(14);
        answer.LifePaid.Should().Be(2);
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(14, "{12}{U}{U}", life: 2));
        new ManaPaymentResolver().Pay(game.Alice, ManaCost.Parse("{12}{U}{U}"), []).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(0);
    }

    // 7
    [Fact]
    public void BothTalismans_PayTheTwoColouredPips_AmongTwelveLands()
    {
        using var game = new TestGame();
        Place(game, "Talisman of Dominance", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{12}{U}{U}");

        answer.Ok.Should().BeTrue();
        answer.Payment.Sources.Should().HaveCount(14);
        answer.Damage.Should().Be(2);
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(14, "{12}{U}{U}", life: 2));
    }

    // 8
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void ALifeAndAnEnergySource_AreEachUsedExactlyOnce(int energy, bool pays)
    {
        using var game = new TestGame(new(Life: 1));
        Place(game, "Mana Confluence", 1);
        Place(game, "Aether Hub", 1);
        Place(game, "Taiga", 10);
        if (energy > 0) game.Alice.GainEnergy(energy);

        var answer = Select(game, game.Alice, "{10}{U}{U}");

        answer.Ok.Should().Be(pays);
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(12, "{10}{U}{U}", life: 1, energy: energy));
        if (!pays) return;
        (answer.LifePaid, answer.Energy).Should().Be((1, 1));
        answer.Payment.Sources.Should().HaveCount(12);
    }

    // 9 — CR 119.4, 120.3, 704.5a: life is paid before the damage lowers it.
    // The verdict is a regression guard; the order is what this asserts anew.
    [Fact]
    public void LifeIsPaidBeforeDamage_SoTheDamageCannotTakeTheLifeNeeded()
    {
        using var game = new TestGame(new(Life: 2));
        Place(game, "Shivan Reef", 1);
        Place(game, "Mana Confluence", 2);
        var cost = ManaCost.Parse("{U}{U}{U}");

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().BeTrue();
        answer.Names.Should().Equal("Mana Confluence", "Mana Confluence", "Shivan Reef");
        answer.Ordered.Should().Be(0);
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, cost, []).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(-1);
    }

    // 9, at a person's seat.
    [Fact]
    public void APersonsSeat_DoesNotAutoPayItsLastLife_ThroughDamageEither()
    {
        using var game = new TestGame(new(Life: 2));
        game.Alice.AutoPayKeepsLastLife = true;
        Place(game, "Shivan Reef", 1);
        Place(game, "Mana Confluence", 2);
        var cost = ManaCost.Parse("{U}{U}{U}");

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().BeFalse();
        answer.Ordered.Should().Be(0);
        new ManaPaymentResolver().AutoPayDeclinesOnlyForLastLife(game.Alice, cost).Should().BeTrue();
    }

    // 10 — CR 107.4f: the life for a Phyrexian pip is reserved.
    [Theory]
    [InlineData(8, 3, false)]
    [InlineData(8, 5, true)]
    [InlineData(12, 3, false)]
    [InlineData(12, 5, true)]
    public void APhyrexianPip_LeavesItsLifeInTheBudget(int taigas, int life, bool pays)
    {
        using var game = new TestGame(new(Life: life));
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", taigas);
        var cost = $"{{{taigas}}}{{U/P}}{{U}}{{U}}";

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().Be(pays);
        answer.Ordered.Should().Be(0);
        // Two splits (mana for the pip, or 2 life), each at most three tiers.
        answer.States.Should().BeLessThanOrEqualTo(2 * 3 * Bound(taigas + 2, $"{{{taigas}}}{{U}}{{U}}{{U}}", life: 2));
        if (!pays) return;
        answer.Payment.PhyrexianLife.Should().Equal(ManaColor.Blue);
        answer.LifePaid.Should().Be(2);
    }

    // 11 — CR 107.4e.
    [Fact]
    public void AHybridPip_IsPaidByAPlainLand_AndTheLifeSourcesPayTheRest()
    {
        using var game = new TestGame(new(Life: 2));
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);

        var answer = Select(game, game.Alice, "{11}{U/R}{U}{U}");

        answer.Ok.Should().BeTrue();
        answer.Payment.Sources.Should().HaveCount(14);
        answer.LifePaid.Should().Be(2);
        answer.Ordered.Should().Be(0);
    }

    // 12 — CR 107.4h.
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void ASnowLifeSource_PaysSnowOnlyWhileTheLifeIsThere(int life, bool pays)
    {
        using var game = new TestGame(new(Life: life));
        LifeLand(game, "{C}", snow: true);
        Place(game, "Island", 1);

        var answer = Select(game, game.Alice, "{S}{U}");

        answer.Ok.Should().Be(pays);
        answer.Ordered.Should().Be(0);
    }

    // 13 — CR 106.6.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestrictedLifeMana_CountsOnlyWhereItsRestrictionAllows(bool creature)
    {
        using var game = new TestGame();
        LifeLand(game, "{U}", restriction: new SpendRestriction("creature spell", spell => spell.Card is Creature));
        Place(game, "Island", 1);
        ICard card = creature ? new Creature("Test creature", "{U}{U}", 1, 1) : new Instant("Test instant", "{U}{U}");
        card.SetOwner(game.Alice);
        card.SetController(game.Alice);

        ManaPaymentResolver.ResetSearchStates();
        var ok = new ManaPaymentResolver().CanAfford(game.Alice, ManaCost.Parse("{U}{U}"), card);

        ok.Should().Be(creature);
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(2 * Bound(2, "{U}{U}", life: 1));
    }

    // 14 — CR 119.4: paying 0 is always possible.
    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void AtZeroLifeOrBelow_FreeSourcesStillPay(int life)
    {
        using var game = new TestGame();
        Place(game, "Mana Confluence", 2);
        var taigas = Place(game, "Taiga", 2);
        game.Alice.LoseLife(20 - life);

        var answer = Select(game, game.Alice, "{R}{G}");

        answer.Ok.Should().BeTrue();
        answer.Payment.Sources.Should().BeEquivalentTo(taigas);
        answer.LifePaid.Should().Be(0);
        answer.Ordered.Should().Be(0);
        Select(game, game.Alice, "{U}").Ok.Should().BeFalse();
    }

    // 15 — CR 119.8.
    [Fact]
    public void APlayerWhoCantLoseLife_PaysWithFreeSourcesOnly()
    {
        using var game = new TestGame();
        Place(game, "Mana Confluence", 2);
        var taigas = Place(game, "Taiga", 2);
        CantLoseLife(game, game.Alice);

        var answer = Select(game, game.Alice, "{R}{G}");

        answer.Ok.Should().BeTrue();
        answer.Payment.Sources.Should().BeEquivalentTo(taigas);
        Select(game, game.Alice, "{U}").Ok.Should().BeFalse();
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
    }

    // 15 — damage is not paying life: it is dealt even then (CR 119.8, 120.3).
    // A regression guard: the ordered search let a painland pay too.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APlayerWhoCantLoseLife_CanStillBeDealtAPainlandsDamage(bool keepsLastLife)
    {
        using var game = new TestGame();
        game.Alice.AutoPayKeepsLastLife = keepsLastLife;
        Place(game, "Shivan Reef", 1);
        CantLoseLife(game, game.Alice);

        Select(game, game.Alice, "{U}").Ok.Should().BeTrue();
    }

    // 16 — CR 107.3, 601.2b: X is announced before the payment.
    [Fact]
    public void AnAnnouncedX_NeedingAThirdColouredSource_IsRefusedWithinTheBound()
    {
        using var game = new TestGame();
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);
        var cost = ManaCost.Parse("{X}{U}{U}{U}").WithX(10);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().BeFalse("only two sources make {U}");
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(14, "{10}{U}{U}{U}", life: 2));
    }

    // ── Auto-pay's tiers ──────────────────────────────────────────────────

    // A regression guard: halving finds the same tier the linear walk did, the
    // fewest priced sources, life before damage.
    [Theory]
    [InlineData("{U}{U}", 1, 0)]
    [InlineData("{U}{U}{U}", 2, 0)]
    [InlineData("{U}{U}{U}{U}", 2, 1)]
    [InlineData("{U}{U}{U}{U}{U}{U}", 2, 3)]
    public void AutoPay_TakesAsFewPricedSourcesAsPay_LifeBeforeDamage(string cost, int life, int damage)
    {
        using var game = new TestGame();
        Place(game, "Shivan Reef", 3);
        Place(game, "Mana Confluence", 2);
        Place(game, "Island", 1);

        var answer = Select(game, game.Alice, cost);

        answer.Ok.Should().BeTrue();
        (answer.LifePaid, answer.Damage).Should().Be((life, damage));
        answer.Ordered.Should().Be(0);
    }

    // With a source searched in order (#5808), the dearest tier costs the most,
    // so auto-pay comes to a priced source only when the cheaper tiers fail.
    [Fact]
    public void WithASourceSearchedInOrder_PricedSourcesItDoesNotNeed_AreNotSearched()
    {
        long States(int confluences)
        {
            using var game = new TestGame();
            // Metalcraft: the Opal reads the board, so it is searched in order.
            Place(game, "Mox Opal", 1);
            Place(game, "Ornithopter", 2);
            Place(game, "Island", 2);
            Place(game, "Mana Confluence", confluences);
            var answer = Select(game, game.Alice, "{2}{U}");
            answer.Ok.Should().BeTrue();
            answer.LifePaid.Should().Be(0);
            return answer.States;
        }

        States(confluences: 8).Should().Be(States(confluences: 0));
    }

    // ── Seats, copies, forks and manual payment ───────────────────────────

    // 17 — the budget is the controller's life, not the owner's.
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void AfterAControlChange_AtFourSeats_TheNewControllersLifeIsTheBudget(int carolsLife, bool pays)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var confluence = (Permanent)game.Place(game.Bob, "Mana Confluence");
        confluence.ChangeController(game.Carol);
        game.Carol.LoseLife(20 - carolsLife);

        var answer = Select(game, game.Carol, "{U}");

        answer.Ok.Should().Be(pays);
        answer.Ordered.Should().Be(0);
        answer.States.Should().BeLessThanOrEqualTo(Bound(1, "{U}", life: 1));
    }

    // 18 — CR 707.2: a copy pays its damage itself, once.
    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public async Task ACopyOfATalisman_AndTheTalisman_AreBudgetedOnceEach(int life, bool pays)
    {
        using var game = new TestGame(new(Life: life), carol: new());
        game.Alice.AutoPayKeepsLastLife = true;
        var talisman = (Permanent)game.Place(game.Alice, "Talisman of Dominance");
        game.Script(game.Alice).QueueFromPile(talisman);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        await game.ResolveAsync();
        copy.GetEffectiveName().Should().Be("Talisman of Dominance");

        var answer = Select(game, game.Alice, "{U}{U}");

        answer.Ok.Should().Be(pays);
        answer.Ordered.Should().Be(0);
        if (!pays) return;
        answer.Damage.Should().Be(2);
        new ManaPaymentResolver(game.Services.Effects).Pay(game.Alice, ManaCost.Parse("{U}{U}"), []).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(1);
    }

    // 19 — a regression guard: a copy of the game answers as the game does.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void AForkOfTheBoard_AnswersTheSame_WithinTheBound(int life, bool pays)
    {
        using var game = new TestGame(new(Life: life));
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);

        var fork = GameStateCloner.Clone(game.Players);
        var payer = fork.PlayerFor(game.Alice);
        ManaPaymentResolver.ResetSearchStates();
        bool ok;
        using (payer.Game!.EnterScope())
            ok = new ManaPaymentResolver().TryAutoSelectSources(payer, ManaCost.Parse("{12}{U}{U}"), out _);

        ok.Should().Be(pays);
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(Bound(14, "{12}{U}{U}", life: life));
    }

    // 20 — the prompt's list.
    [Theory]
    [InlineData("{12}{U}", 14)]
    [InlineData("{12}{U}{U}", 0)]
    public void TheManualList_OnTheBigBoard_IsBuiltWithinTheBound(string cost, int listed)
    {
        using var game = new TestGame(new(Life: 1));
        Place(game, "Mana Confluence", 2);
        Place(game, "Taiga", 12);

        ManaPaymentResolver.ResetSearchStates();
        var options = new ManaPaymentResolver(game.Services.Effects)
            .OptionsFor(game.Alice, ManaCost.Parse(cost), spend: null, exclude: null, autoAvailable: false);

        output.WriteLine($"{cost}: {ManaPaymentResolver.SearchStatesTotal} states");
        options.Sources.Should().HaveCount(listed);
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo((14 + 1) * Bound(14, cost, life: 1));
    }

    // 21 — named sources, every one of them activated.
    [Fact]
    public void NamedSources_WhoseLifeCannotAllBePaid_AreRefusedWithinTheBound()
    {
        using var game = new TestGame(new(Life: 1));
        var sources = Place(game, "Mana Confluence", 2).Concat(Place(game, "Taiga", 12)).Cast<ICard>().ToList();

        ManaPaymentResolver.ResetSearchStates();
        var ok = new ManaPaymentResolver(game.Services.Effects)
            .SourcesPay(game.Alice, ManaCost.Parse("{12}{U}{U}"), sources);

        ok.Should().BeFalse();
        ManaPaymentResolver.OrderedSearchStatesTotal.Should().Be(0);
        ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(Bound(14, "{12}{U}{U}", life: 1));
    }

    // ── Same verdicts and selections ──────────────────────────────────────

    // 22 — a regression guard: on boards small enough for the ordered search,
    // the two searches agree, and the plan pays exactly what it says.
    [Fact]
    public async Task OnSeededSmallBoards_TheResourceSearch_AgreesWithTheOrderedSearch_AndItsPlanPays()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var resolver = new ManaPaymentResolver(game.Services.Effects);
        var pools = new[] { "Mana Confluence", "Aether Hub", "Shivan Reef", "Talisman of Dominance" }
            .ToDictionary(name => name, name => Place(game, name, 2));
        var landNames = new[] { "Island", "Mountain", "Forest", "Swamp", "Taiga", "Snow-Covered Island" };
        var lands = landNames.ToDictionary(name => name, name => Place(game, name, 6));
        var costs = new[]
        {
            "{U}", "{U}{U}", "{1}{U}", "{2}{U}{B}", "{3}{R}{G}", "{U}{U}{U}", "{4}{U}", "{C}{U}", "{6}",
            "{U/R}{U}", "{2}{U/B}{U/B}", "{U/P}{U}", "{2}{B/P}{B/P}", "{S}{U}", "{S}{S}{1}", "{5}{R}{U}{U}",
        };
        var disagreements = new List<string>();
        var paid = 0;

        for (var seed = 0; seed < 300; seed++)
        {
            var random = new System.Random(seed);
            var board = pools.Values.SelectMany(copies => copies.Take(random.Next(3))).ToList();
            var wanted = Math.Min(random.Next(7), 8 - board.Count);
            var taken = landNames.ToDictionary(name => name, _ => 0);
            for (var i = 0; i < wanted; i++)
            {
                var name = landNames[random.Next(landNames.Length)];
                board.Add(lands[name][taken[name]++]);
            }
            board = board.OrderBy(_ => random.Next()).ToList();

            var life = random.Next(5);
            var energy = random.Next(3);
            var keep = random.Next(2) == 1;
            alice.SetLifeTotal(life);
            alice.PayEnergy(alice.EnergyCounters);
            if (energy > 0) alice.GainEnergy(energy);

            var cost = ManaCost.Parse(costs[random.Next(costs.Length)]);
            var splits = cost.PhyrexianPips.Count == 0 ? [Array.Empty<ManaColor>()] : cost.PhyrexianSplits().ToArray();
            var split = splits[random.Next(splits.Length)];
            var reserved = 2 * split.Count;
            var plain = split.Count == 0 ? cost : cost.PayPhyrexian(split);
            // A Phyrexian pip left to mana is one of its colour.
            plain = plain.PayPhyrexian(Array.Empty<ManaColor>());

            var options = board.Select(card => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
                    .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, alice))
                    .SelectMany(a => ProjectedManaAbility.For(a, null, includeFeeders: true, demand: plain.MaximumManaPayment))
                    .ToList())
                .Where(group => group.Count > 0).ToList();

            var expected = ManaPaymentResolver.FindOrderedPayment(alice.ManaPool, options, plain, null,
                everySource: false, required: -1, manual: false, keepLastLife: keep, reservedLife: reserved);
            var actual = ManaPaymentResolver.FindPayment(alice.ManaPool, options, plain, null,
                everySource: false, keepLastLife: keep, reservedLife: reserved);

            var label = $"seed {seed}: {cost.ToBraceString()} life {life} energy {energy} keep {keep} reserved {reserved} "
                + $"[{string.Join(", ", board.Select(c => c.Name))}]";
            if ((expected is null) != (actual is null))
            {
                disagreements.Add($"{label}: ordered {(expected is null ? "no" : "yes")}, resource {(actual is null ? "no" : "yes")}");
                continue;
            }
            if (actual is null) continue;

            static (int Life, int Damage, int Energy) Price(IEnumerable<IManaAbility> steps) => (
                steps.Sum(a => a.ExtraCost is { DamageToController: 0 } p ? p.Life : 0),
                steps.Sum(a => a.ExtraCost?.DamageToController ?? 0),
                steps.Sum(a => a.ExtraCost?.Energy ?? 0));
            var was = Price(expected!);
            var now = Price(actual);
            // Least life and damage first, then least energy: a life saved may
            // cost an energy the ordered search's first witness did not spend.
            if (actual.Count != expected!.Count
                || (now.Life + now.Damage, now.Energy).CompareTo((was.Life + was.Damage, was.Energy)) > 0)
                disagreements.Add($"{label}: ordered {expected.Count} sources {was}, resource {actual.Count} sources {now}");

            paid++;
            foreach (var step in actual)
                if (await resolver.TryProduceAsync(step, alice, null, default, () => { }) is null)
                    disagreements.Add($"{label}: {((ICard)step.Source).Name} refused to activate");
            if (!alice.ManaPool.CanPay(plain)) disagreements.Add($"{label}: the plan does not pay");
            if (alice.LifeTotal != life - now.Life - now.Damage || alice.EnergyCounters != energy - now.Energy)
                disagreements.Add($"{label}: life {alice.LifeTotal}, energy {alice.EnergyCounters}, planned {now}");

            alice.EmptyManaPool();
            foreach (var card in board.Where(c => c.IsTapped)) card.Untap();
        }

        output.WriteLine($"{paid} of 300 boards paid");
        disagreements.Should().BeEmpty();
        paid.Should().BeInRange(60, 260, "the seeds cover both verdicts");
    }

    private static void CantLoseLife(TestGame game, Player player) =>
        game.Services.Replacements.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => ReferenceEquals(loss.Target, player), (_, _) => null, prohibition: true));
}
