using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.180 harmonize, in real games: the seat's offer, the tap of a creature in the total cost
/// (CR 601.2b, 601.2f) and the exile on every exit from the stack.</summary>
public sealed class HarmonizeInAGameTests
{
    private const string Whisper = "Unending Whisper";

    private static PriorityAction.CastSpell Harmonize(ICard card, string cost = "{5}{U}",
        params IAdditionalCost[] additional) =>
        new(card, [], AlternativeCost: new HarmonizeAlternativeCost(ManaCost.Parse(cost)),
            AdditionalCosts: additional.Length == 0 ? null : additional);

    private static bool Offered(TestGame game, Player player, ICard card) =>
        (KeywordLines.Offer(game, player).CastOptions ?? []).Any(
            option => option.CardInstanceId == card.InstanceId && option.Id == "harmonize");

    private static (Card Spell, Card Drawn) Whispering(TestGame game, Player? caster = null)
    {
        caster ??= game.Alice;
        var card = game.Place(caster, Whisper, ZoneType.Graveyard);
        var drawn = game.Place(caster, "Island", ZoneType.Library);
        return (card, drawn);
    }

    /// <summary>A creature whose controller has had it since before this turn.</summary>
    private static Permanent Creature(TestGame game, string name, Player? controller = null) =>
        (Permanent)game.Place(controller ?? game.Alice, name);

    [Fact]
    public void UnendingWhisperInTheGraveyard_IsOfferedForItsHarmonizeCost_WithACreatureToTap()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");

        Offered(game, game.Alice, card).Should().BeTrue(
            "{5}{U} less the 3 power of the creature tapped is {2}{U} (CR 702.180a, 601.2f)");
    }

    [Fact]
    public async Task TappingAThreeThree_PaysTwoAndBlue_DrawsAndExiles()
    {
        using var game = new TestGame();
        var (card, drawn) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().Equal(giant);
            return options;
        });

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        giant.IsTapped.Should().BeTrue("the creature is tapped as a cost (CR 702.180b)");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        drawn.Zone.Should().Be(ZoneType.Hand);
        card.Zone.Should().Be(ZoneType.Exile, "a harmonized spell is exiled as it leaves the stack (CR 702.180a)");
    }

    [Theory]
    [InlineData("Craw Wurm", "{U}{U}", true)] // 6 power takes all five generic; {U} is still owed.
    [InlineData("Craw Wurm", "", false)]
    [InlineData("Wall of Omens", "{U}{5}", true)] // 0 power takes nothing off.
    [InlineData("Wall of Omens", "{U}{4}", false)]
    public void TheReductionIsGenericOnly_AndNeverBelowZero(string creature, string pool, bool offered)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        Creature(game, creature);
        if (pool.Length > 0) game.AddMana(game.Alice, pool);

        Offered(game, game.Alice, card).Should().Be(offered);
    }

    [Fact]
    public async Task ASummoningSickCreatureMayBeTapped_ButNotATappedOne_ANonCreatureOrAnOpponents()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var sick = (Permanent)game.Enter(game.Alice, "Hill Giant");
        sick.HasSummoningSickness.Should().BeTrue();
        var tapped = Creature(game, "Hill Giant");
        tapped.Tap();
        game.Place(game.Alice, "Sol Ring");
        Creature(game, "Hill Giant", game.Bob);
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().Equal(sick);
            return options;
        });

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        sick.IsTapped.Should().BeTrue("CR 302.6 concerns {T} and attacking, not this cost");
    }

    [Theory]
    [InlineData("{U}{5}", 0)] // the full cost is payable: declining is offered
    [InlineData("{U}{2}", 1)] // it is not: a creature must be tapped
    public async Task DecliningIsOfferedOnlyWhenTheFullCostIsPayable(string pool, int minimum)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        game.AddMana(game.Alice, pool);
        var seen = -1;
        game.SetAgent(game.Alice, new Watching(game.Script(game.Alice), request =>
        {
            seen = request.Min;
            return request.Min == 0 ? [] : [.. request.Candidates];
        }));

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();

        seen.Should().Be(minimum);
        giant.IsTapped.Should().Be(minimum == 1);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AManaCreatureTappedForHarmonize_PaysNoMana()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var elf = Creature(game, "Elvish Mystic");
        game.AddMana(game.Alice, "{U}{3}"); // {4}{U} is left after tapping it, and the elf's {G} is the fifth

        Offered(game, game.Alice, card).Should().BeFalse("the creature cannot pay both ways (CR 601.2g-h)");
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeFalse();
        elf.IsTapped.Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ATax_AnotherReductionAndAMinimum_ApplyInTheOrderOfTheTotalCost()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var wurm = Creature(game, "Craw Wurm");
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.Place(game.Alice, "Goblin Electromancer");
        game.Place(game.Bob, "Trinisphere");
        game.AddMana(game.Alice, "{U}{2}"); // {5}{U} + 1 - 1 - 6 is {U}; the minimum makes it three
        game.Script(game.Alice).QueueChoice(options => [wurm]);

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();

        wurm.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("CR 601.2f: increases, reductions, then minimums");
    }

    [Theory]
    [InlineData("choice")]
    [InlineData("mana")]
    public async Task CancellingTheCast_LeavesTheCreatureUntappedAndTheCardInTheGraveyard(string at)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        var lands = Enumerable.Range(0, 3).Select(_ => Creature(game, "Island")).ToList();
        var script = game.Script(game.Alice);
        if (at == "choice")
            script.QueueChoice(_ => throw new CastCancelledException());
        else
        {
            script.QueueChoice(options => options);
            script.QueueMana(_ => throw new CastCancelledException());
        }

        var cast = false;
        try
        {
            cast = await game.ActAsync(game.Alice, Harmonize(card));
        }
        catch (CastCancelledException)
        {
            // The harness's script throws through; a seat's prompt answers with a cancel.
        }

        cast.Should().BeFalse();
        giant.IsTapped.Should().BeFalse("CR 732.1");
        lands.Should().OnlyContain(land => !land.IsTapped);
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Fact]
    public async Task Countered_TheCardIsExiled()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "{U}{U}");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.GetAll().Single())).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("Remand", "{U}{1}")]
    [InlineData("Venser, Shaper Savant", "{U}{U}{2}")]
    public async Task ReturnedOrCounteredToHand_TheCardIsExiled(string spell, string mana)
    {
        using var game = new TestGame();
        var (card, drawn) = Whispering(game);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        var answer = game.Place(game.Bob, spell, ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Library);
        game.AddMana(game.Bob, mana);
        (await game.CastAsync(game.Bob, answer, game.Services.Stack.GetAll().Single())).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Zone.Should().Be(ZoneType.Library, "the spell left the stack without resolving");

        card.Zone.Should().Be(ZoneType.Exile, "it is exiled instead of going anywhere else (CR 702.180a)");
        game.Alice.Zones.Hand.GetCards().Should().NotContain(card);
    }


    [Fact]
    public async Task UrenisRebuff_HarmonizedWithItsTargetGone_IsExiled()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Ureni's Rebuff", ZoneType.Graveyard);
        Creature(game, "Hill Giant");
        var target = Creature(game, "Grizzly Bears", game.Bob);
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task MammothBellow_IsCastForItsHarmonizeCost_ByASeat()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Mammoth Bellow", ZoneType.Graveyard);
        Creature(game, "Craw Wurm");
        game.AddMana(game.Alice, "{G}{U}{R}"); // {5}{G}{U}{R} less 5 of the 6 power
        game.Script(game.Alice).QueueChoice(options => options);

        (await game.ActAsync(game.Alice, Harmonize(card, "{5}{G}{U}{R}"))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Elephant");
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public void ItIsNotOfferedFromHand_AnOpponentsGraveyardOrAtInstantSpeed()
    {
        using var game = new TestGame();
        var inHand = game.Place(game.Alice, Whisper, ZoneType.Hand);
        var theirs = game.Place(game.Bob, Whisper, ZoneType.Graveyard);
        var mine = game.Place(game.Alice, Whisper, ZoneType.Graveyard);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");

        Offered(game, game.Alice, inHand).Should().BeFalse();
        Offered(game, game.Alice, theirs).Should().BeFalse();
        Offered(game, game.Alice, mine).Should().BeTrue();
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        Offered(game, game.Alice, mine).Should().BeFalse("a sorcery keeps its timing (CR 307.1)");
    }

    [Fact]
    public async Task TheHandCast_StillCostsTheManaCostAndGoesToTheGraveyard()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Whisper, ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.AddMana(game.Alice, "{U}");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("price")]
    [InlineData("twice")]
    [InlineData("theirs")]
    [InlineData("hand")]
    public async Task AForgedProposalIsRefused(string forgery)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var mine = Creature(game, "Hill Giant");
        var other = Creature(game, "Grizzly Bears");
        var theirs = Creature(game, "Hill Giant", game.Bob);
        game.AddMana(game.Alice, "{U}{5}");
        var cast = forgery switch
        {
            "price" => Harmonize(card, "{U}"),
            "twice" => Harmonize(card, "{5}{U}", new HarmonizeTapCost(card, mine), new HarmonizeTapCost(card, other)),
            "theirs" => Harmonize(card, "{5}{U}", new HarmonizeTapCost(card, theirs)),
            _ => new PriorityAction.CastSpell(card, [], AdditionalCosts: [new HarmonizeTapCost(card, mine)]),
        };

        (await game.ActAsync(game.Alice, cast)).Should().BeFalse();

        card.Zone.Should().Be(ZoneType.Graveyard);
        new[] { mine, other, theirs }.Should().OnlyContain(c => !c.IsTapped);
    }

    [Fact]
    public async Task AnOfferedProposalWithItsCreature_PaysWithoutAsking()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");

        (await game.ActAsync(game.Alice, Harmonize(card, "{5}{U}", new HarmonizeTapCost(card, giant)))).Should().BeTrue();

        giant.IsTapped.Should().BeTrue();
    }

    [Fact]
    public void TheCreatureThatLeftAndReturned_IsNotTheOneChosen()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        var cost = new HarmonizeTapCost(card, giant);
        cost.CanPay(game.Alice).Should().BeTrue();

        game.Leave(giant, ZoneType.Hand);
        game.Services.Zones.MoveCard(giant, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        cost.CanPay(game.Alice).Should().BeFalse("CR 400.7: it is a new object");
    }

    /// <summary>CR 107.3a, 702.180a-b: the harmonize cost of an {X} spell: the creature reduces the mana, not X.</summary>
    [Fact]
    public async Task WithXInTheCost_ThePowerReducesTheGenericManaNotX()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Sorcery("Harmonize X proof", "{X}{R}{R}")
            .WithAbility(new HarmonizeDef("{X}{R}{R}"))
            .Spell(static _ => { }, new EffectDef.ExileTopForPlay(QuantityDef.AnnouncedX) { Expiry = ExilePlayExpiry.EndOfYourNextTurn })
            .Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Graveyard);
        foreach (var name in (string[])["Forest", "Mountain", "Island"]) game.Place(game.Alice, name, ZoneType.Library);
        var library = game.Alice.Zones.Library.GetCards().ToList();
        var giant = Creature(game, "Craw Wurm"); // power 6
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueChoice(options => options);
        game.Script(game.Alice).QueueX(3);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell((ICard)card, [],
            AlternativeCost: new HarmonizeAlternativeCost(ManaCost.Parse("{X}{R}{R}"))))).Should().BeTrue();
        giant.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{3}{R}{R} less 6 is {R}{R}");
        await game.ResolveAsync();

        library.Should().OnlyContain(c => c.Zone == ZoneType.Exile);
        ((ICard)card).Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task ABotSeatTapsAndCompletesTheCast()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Whisper, ZoneType.Graveyard);
        var drawn = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var giant = Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        var bot = new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default", PrioritySearchEnabled: false));
        game.SetAgent(game.Alice, bot);

        var offered = Majik.Core.Api.OfferedPriorityActions.For(game.Context(game.Alice), game.Services.Effects);
        var cast = offered.OfType<PriorityAction.CastSpell>().Single(a => ReferenceEquals(a.Card, card));
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();

        giant.IsTapped.Should().BeTrue();
        drawn.Zone.Should().Be(ZoneType.Hand);
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public void TheOfferChecksAtMostOneCreatureAtATime_OverFortyCreaturesAndTenCards()
    {
        using var game = new TestGame();
        var cards = Enumerable.Range(0, 10).Select(_ => game.Place(game.Alice, Whisper, ZoneType.Graveyard)).ToList();
        for (var i = 0; i < 40; i++) Creature(game, "Grizzly Bears");
        game.AddMana(game.Alice, "{U}"); // nothing is payable, so every creature is tried

        var started = System.Diagnostics.Stopwatch.StartNew();
        cards.Should().OnlyContain(card => !Offered(game, game.Alice, card));
        started.Stop();

        started.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));
    }

    private sealed class Watching(ScriptedAgent script, Func<ChoiceRequest, IReadOnlyList<object>> answer)
        : StubAgent, IPlayerAgent
    {
        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct) =>
            Task.FromResult(answer(request));

        public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
            GameContext context, Majik.Core.Payments.PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
