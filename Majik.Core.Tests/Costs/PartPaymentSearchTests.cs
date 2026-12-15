using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5985 step 2 — the one search for what pays part of a spell's total cost
/// (convoke CR 702.51a, delve CR 702.66a, improvise CR 702.126a): the cast is
/// offered exactly when some choice of objects, each paying for one mana,
/// leaves a rest the mana pays with those objects set aside (CR 601.2g-h), and
/// a bot gives the objects that search names. Real casts through
/// <see cref="TestGame"/>.
/// </summary>
[Trait("NotAGuard", "plays its own casts in real games")]
public sealed class PartPaymentSearchTests
{
    private static bool Offered(TestGame game, ICard spell) =>
        new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null) is null;

    private static Permanent Creature(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    /// <summary>The prompt, answered with what the bot's recommendation names.</summary>
    private sealed class Recommending(ScriptedAgent inner) : StubAgent, IPlayerAgent
    {
        public List<ChoiceRequest> Requests { get; } = [];

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext ctx, ChoiceRequest req, CancellationToken ct = default)
        {
            Requests.Add(req);
            if (req.PaysPartOfTotal is not { } hint) return inner.ChooseAsync(ctx, req, ct);
            return Task.FromResult<IReadOnlyList<object>>(hint.Recommended.Take(Math.Max(0, req.Max)).Cast<object>().ToList());
        }

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext ctx, PaymentRequest request, CancellationToken ct = default) =>
            inner.ChoosePaymentAsync(ctx, request, ct);

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct = default) =>
            inner.ChooseTargetsAsync(ctx, request, ct);
    }

    private static Recommending Bot(TestGame game, Player player)
    {
        var agent = new Recommending(game.Script(player));
        game.SetAgent(player, agent);
        return agent;
    }

    private static Card Spell(TestGame game, string price, params string[] keywords)
    {
        var card = new Creature("Test spell", price, 1, 1);
        card.ChangeOwner(game.Alice);
        foreach (var keyword in keywords) card.AddAbility(new KeywordAbility(keyword, card, game.Alice));
        game.Place(game.Alice, card, ZoneType.Hand);
        return card;
    }

    private static PartPaymentSearch Search(TestGame game, Card spell, ICard? tapped = null)
    {
        var total = TotalCost.ForCast(spell, game.Alice, game.Players);
        var spend = tapped is null ? total.Spend : total.Spend.Withholding([tapped]);
        return TotalCostPayments.SearchFor(spell, game.Alice, total.Mana, total, spend, [],
            TotalCostPayments.KindsOn(spell), null, new ManaAvailability(PaymentContext.For(game.Alice)));
    }

    [Fact]
    public async Task Convoke_TwoSourcesShareOneEnergy_ButConvokingDoesNotSpendIt()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{G}{G}", "Convoke");
        game.Alice.GainEnergy(1);
        var bears = Enumerable.Range(0, 2).Select(_ => Creature(game, game.Alice, "Grizzly Bears")).ToList();
        foreach (var bear in bears)
            bear.AddAbility(new ManaAbility(bear, game.Alice, ManaCost.Parse("{G}"), canActivateCheck: null,
                additionalCostPayer: ManaAbilityCosts.PayEnergy(1)));
        var bot = Bot(game, game.Alice);

        Offered(game, spell).Should().BeTrue();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        bot.Requests.Single(r => r.PaysPartOfTotal != null).PaysPartOfTotal!.Recommended.Should().ContainSingle();
        bears.Should().OnlyContain(b => b.IsTapped);
        game.Alice.EnergyCounters.Should().Be(0);
    }

    [Fact]
    public void Convoke_OneFixedTapCannotPayAgain()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{G}", "Convoke");
        var first = Creature(game, game.Alice, "Grizzly Bears");
        Search(game, spell, first).Exists().Should().BeFalse();
        var other = Creature(game, game.Alice, "Grizzly Bears");
        Search(game, spell, first).Recommend().Should().Equal(other);
    }

    [Fact]
    public async Task ImproviseThenConvoke_TheWhiteArtifactCreaturePaysWhite()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{1}{W}", "Improvise", "Convoke");
        var white = Creature(game, game.Alice, "Court Homunculus");
        var other = Creature(game, game.Alice, "Ornithopter");
        var bot = Bot(game, game.Alice);

        Offered(game, spell).Should().BeTrue();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        bot.Requests.Where(r => r.PaysPartOfTotal != null).SelectMany(r => r.PaysPartOfTotal!.Recommended)
            .Should().BeEquivalentTo(new[] { white, other });
        (white.IsTapped, other.IsTapped).Should().Be((true, true));
    }

    [Fact]
    public void Delve_GraveyardPermanentsKeepTheirExileOrderEvenWithManaToSpare()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{1}", "Delve");
        game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.AddMana(game.Alice, "{C}");
        Search(game, spell).Recommend().Should().Equal(land);
    }

    [Fact]
    public void Delve_TheCardExiledForManaIsNotAlsoAvailableForDelve()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{1}{B}", "Delve");
        var source = Creature(game, game.Alice, "Grizzly Bears");
        var exile = new ExileGraveyardCardsCost(1, "a land card", c => c.Name == "Forest");
        source.AddAbility(new ManaAbility(source, game.Alice, ManaCost.Parse("{B}"),
            ManaRead.Cost(() => exile.CanPay(game.Alice)), ManaAbilityCosts.Pays(exile), tapsAsCost: true));
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Offered(game, spell).Should().BeFalse();
        var spare = game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        Offered(game, spell).Should().BeTrue();
        Search(game, spell).Recommend().Should().Equal(spare);
    }

    [Fact]
    public void Delve_AnActivationCanReadWhatAnotherActivationLeftInTheGraveyard()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{1}{B}{B}", "Delve");
        var source = Creature(game, game.Alice, "Grizzly Bears");
        var filter = Creature(game, game.Alice, "Savannah Lions");
        var exile = new ExileGraveyardCardsCost(1, "a card");
        source.AddAbility(new ManaAbility(source, game.Alice, ManaCost.Parse("{C}"),
            ManaRead.Cost(() => exile.CanPay(game.Alice)), ManaAbilityCosts.Pays(exile), tapsAsCost: true));
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var opt = game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        // Both cards are eligible for exile. The filter needs Opt
        // still present after the first activation, before paying delve.
        filter.AddAbility(new ManaAbility(filter, game.Alice, ManaCost.Parse("{B}{B}"),
            ManaRead.Graveyard(filter, cards => cards.Contains(opt)), ManaAbilityCosts.PayMana(ManaCost.Parse("{1}"))));
        Offered(game, spell).Should().BeTrue();
        Search(game, spell).Recommend().Should().Equal(opt);
    }

    [Fact]
    public void ChordOfCalling_UsesTheLockedXAndCountsTriggeredManaOnce()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var chord = game.Place(game.Alice, "Chord of Calling", ZoneType.Hand);
        game.Place(game.Alice, "Forest");
        ColorChoice.Of(game.Place(game.Alice, "Caged Sun"))!.Choose(ManaColor.Green);
        Creature(game, game.Alice, "Llanowar Elves");
        var bear = Creature(game, game.Alice, "Grizzly Bears");

        PartPaymentSearch At(int x)
        {
            var total = TotalCost.ForCast(chord, game.Alice, game.Players, x: x);
            return TotalCostPayments.SearchFor(chord, game.Alice, total.Mana, total, total.Spend, [],
                TotalCostPayments.KindsOn(chord), null, new ManaAvailability(PaymentContext.For(game.Alice)));
        }

        game.Services.Triggers.HasManaAdded.Should().BeTrue();
        At(1).Recommend().Should().Equal([bear], "the Forest makes two green and the Elves make one");
        At(2).Exists().Should().BeFalse("the Elves cannot also convoke");
    }

    [Fact]
    public void DistinctPricedSourcesCannotBothTapAndConvoke()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{15}", "Convoke");
        game.Alice.GainEnergy(14);
        for (var i = 1; i <= 14; i++)
        {
            var bear = Creature(game, game.Alice, "Grizzly Bears");
            bear.AddAbility(new ManaAbility(bear, game.Alice, ManaCost.Parse("{G}"), canActivateCheck: null,
                additionalCostPayer: ManaAbilityCosts.PayEnergy(i)));
        }
        var search = Search(game, spell);
        search.Exists().Should().BeFalse();
        search.Questions.Should().Be(0);
        game.AddMana(game.Alice, "{C}");
        Search(game, spell).Exists().Should().BeTrue();
    }

    [Fact]
    public void ARepeatableSacrificeDoesNotMultiplyTheSearchForParts()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{9}{W}", "Convoke");
        game.Place(game.Alice, "Phyrexian Altar");
        foreach (var name in new[] { "Savannah Lions", "Grizzly Bears", "Watchwolf", "Raging Goblin", "Ornithopter",
                     "Memnite", "Court Homunculus", "Craw Wurm", "Serra Angel" })
            Creature(game, game.Alice, name);
        var search = Search(game, spell);
        search.Exists().Should().BeFalse();
        search.Questions.Should().Be(0, "nine creatures can pay at most nine units between sacrificing and convoking");
    }

    // ── Mana abilities that tap another creature (CR 601.2g-h) ──────────

    /// <summary>Stoke the Flames {2}{R}{R} with {C}{C} floating and a Springleaf
    /// Drum ("{T}, tap an untapped creature you control: add one mana of any
    /// color"). The Goblin convokes for {R}; the Drum, tapping the Bears,
    /// makes the other {R}. Whether it is offered must not depend on which
    /// creature entered the battlefield first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Convoke_WithASpringleafDrum_IsOfferedWhicheverCreatureEnteredFirst(bool bearsFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        game.Place(game.Alice, "Springleaf Drum");
        if (bearsFirst)
        {
            Creature(game, game.Alice, "Grizzly Bears");
            Creature(game, game.Alice, "Raging Goblin");
        }
        else
        {
            Creature(game, game.Alice, "Raging Goblin");
            Creature(game, game.Alice, "Grizzly Bears");
        }
        game.AddMana(game.Alice, "{C}{C}");

        Offered(game, stoke).Should().BeTrue("the Goblin pays {R} by convoking and the Bears are the Drum's helper for the other {R}");
    }

    /// <summary>The same cast, played: the bot taps the Goblin to convoke and
    /// leaves the Bears for the Drum, in either order, and nothing is reversed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Convoke_WithASpringleafDrum_TheBotConvokesTheGoblin_AndTheBearsHelpTheDrum(bool bearsFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        var drum = (Permanent)game.Place(game.Alice, "Springleaf Drum");
        Permanent bears, goblin;
        if (bearsFirst)
        {
            bears = Creature(game, game.Alice, "Grizzly Bears");
            goblin = Creature(game, game.Alice, "Raging Goblin");
        }
        else
        {
            goblin = Creature(game, game.Alice, "Raging Goblin");
            bears = Creature(game, game.Alice, "Grizzly Bears");
        }
        game.AddMana(game.Alice, "{C}{C}");
        var seen = Bot(game, game.Alice);

        (await game.CastAsync(game.Alice, stoke, game.Bob)).Should().BeTrue();

        seen.Requests.Single(r => r.PaysPartOfTotal != null).PaysPartOfTotal!.Recommended.Should().Equal(goblin);
        (goblin.IsTapped, bears.IsTapped, drum.IsTapped).Should().Be((true, true, true));
    }

    // ── The bot gives the objects that pay and no others ─────────────────

    /// <summary>Conclave Tribunal {3}{W} with {C}{C}{C} floating: only the white
    /// Lions can pay {W} by convoking; the Bears, placed first, would pay {1}
    /// the mana already pays. The recommendation is the Lions alone (CR 702.51a).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Convoke_TheBotTapsOnlyTheCreatureThatPaysWhatManaCannot(bool bearsFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var tribunal = game.Place(game.Alice, "Conclave Tribunal", ZoneType.Hand);
        Permanent bears, lions;
        if (bearsFirst)
        {
            bears = Creature(game, game.Alice, "Grizzly Bears");
            lions = Creature(game, game.Alice, "Savannah Lions");
        }
        else
        {
            lions = Creature(game, game.Alice, "Savannah Lions");
            bears = Creature(game, game.Alice, "Grizzly Bears");
        }
        var wurm = Creature(game, game.Bob, "Craw Wurm");
        game.AddMana(game.Alice, "{C}{C}{C}");
        var seen = Bot(game, game.Alice);

        (await game.CastAsync(game.Alice, tribunal, wurm)).Should().BeTrue();

        seen.Requests.Single(r => r.PaysPartOfTotal != null).PaysPartOfTotal!.Recommended.Should().Equal(lions);
        (lions.IsTapped, bears.IsTapped).Should().Be((true, false));
    }

    /// <summary>Two games from the same state recommend the same objects in the same
    /// order: the search is a pure function of the board (fork and replay, CR 601.2).</summary>
    [Fact]
    public void TheRecommendation_IsTheSameInTwoGamesFromTheSameBoard()
    {
        List<string> Recommend()
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            var card = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
            foreach (var name in new[] { "Raging Goblin", "Grizzly Bears", "Raging Goblin", "Court Homunculus", "Springleaf Drum", "Llanowar Elves" })
                game.Place(game.Alice, name);
            game.AddMana(game.Alice, "{C}{C}");
            var total = TotalCost.ForCast(card, game.Alice, game.Players);
            var search = TotalCostPayments.SearchFor(card, game.Alice, total.Mana, total, total.Spend, [],
                TotalCostPayments.KindsOn(card), null, new ManaAvailability(PaymentContext.For(game.Alice)));
            return search.Recommend()!.Select(c => c.Name).ToList();
        }

        var first = Recommend();
        first.Should().NotBeEmpty();
        Recommend().Should().Equal(first);
    }
}
