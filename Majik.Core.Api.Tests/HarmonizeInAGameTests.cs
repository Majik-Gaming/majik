using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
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
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.180 harmonize, in real games: the seat's offer, the tap of a creature in the total cost
/// (CR 601.2b, 601.2f) and the exile on every exit from the stack.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("Harmonize payment, graveyard cast restrictions, and exile on stack exits through other cards.")]
public sealed class HarmonizeInAGameTests(ITestOutputHelper output)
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
        giant.IsTapped.Should().BeFalse("CR 734.1");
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

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Elephant Token");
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

        cards.Should().OnlyContain(card => !Offered(game, game.Alice, card));
    }

    /// <summary>CR 601.2g-h: a creature sacrificed for mana is gone when the cost taps it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCreatureToTap_CannotAlsoBeSacrificedForMana(bool another)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var bears = another ? Creature(game, "Grizzly Bears") : null;
        game.AddMana(game.Alice, "{U}{1}"); // {2}{U} with the Giant tapped: one short

        Offered(game, game.Alice, card).Should().Be(another);
        if (bears is null) return;
        game.Script(game.Alice).QueueChoice(_ => [giant]);
        game.Script(game.Alice).QueueManaFrom(altar);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();

        giant.IsTapped.Should().BeTrue();
        giant.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 702.51a, 702.180b: one creature is tapped for one of the two, not for both.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithConvoke_TheHarmonizeCreatureDoesNotConvokeAsWell(bool another)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        card.AddAbility(new KeywordAbility("Convoke", card, game.Alice));
        var giant = Creature(game, "Hill Giant");
        var bears = another ? Creature(game, "Grizzly Bears") : null;
        game.AddMana(game.Alice, "{U}{1}");

        Offered(game, game.Alice, card).Should().Be(another);
        var asked = new List<IReadOnlyList<object>>();
        game.SetAgent(game.Alice, new Watching(game.Script(game.Alice), request =>
        {
            asked.Add([.. request.Candidates]);
            return request.HarmonizeAnswer is not null ? [giant] : [.. request.Candidates.Take(request.Max)];
        }));
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().Be(another);

        giant.IsTapped.Should().Be(another);
        if (bears is null) return;
        bears.IsTapped.Should().BeTrue();
        asked.Should().HaveCount(2);
        asked[1].Should().Equal(bears);
    }

    /// <summary>CR 601.2f: the total is locked in before mana abilities are activated.</summary>
    [Fact]
    public async Task PowerLostToAManaAbility_DoesNotRaiseTheLockedCost()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var homunculus = Creature(game, "Court Homunculus"); // a 1/1, or a 2/2 beside another artifact
        var treasure = Majik.Core.Tokens.TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        homunculus.GetEffectivePower().Should().Be(2);
        game.AddMana(game.Alice, "{U}{2}"); // {3}{U}, and the Treasure is the fourth

        Offered(game, game.Alice, card).Should().BeTrue();
        game.Script(game.Alice).QueueChoice(options => options);
        game.Script(game.Alice).QueueManaFrom(treasure);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();

        homunculus.IsTapped.Should().BeTrue();
        treasure.Zone.Should().NotBe(ZoneType.Battlefield);
        homunculus.GetEffectivePower().Should().Be(1);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    /// <summary>CR 107.1b: a negative power takes nothing off and adds nothing.</summary>
    [Theory]
    [InlineData("{U}{5}", true)]
    [InlineData("{U}{4}", false)]
    public async Task ANegativePowerCountsAsZero(string pool, bool cast)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var rumbler = Creature(game, "Char-Rumbler");
        rumbler.GetEffectivePower().Should().Be(-1);
        game.AddMana(game.Alice, pool);

        Offered(game, game.Alice, card).Should().Be(cast);
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().Be(cast);
        rumbler.IsTapped.Should().Be(cast);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenCreatureMayBeTapped_AndTheSpellIsExiledToItsOwner(int seats)
    {
        using var game = seats == 2 ? new TestGame()
            : new TestGame(carol: new TestSeat(), dave: new TestSeat());
        game.Players.Should().HaveCount(seats);
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant", game.Bob);
        giant.SetController(game.Alice);
        game.Bob.Zones.Battlefield.RemoveCard(giant);
        game.Alice.Zones.Battlefield.AddCard(giant);
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        await game.ResolveAsync();

        giant.IsTapped.Should().BeTrue();
        game.Alice.Zones.Exile.GetCards().Should().Contain(card);
    }

    /// <summary>CR 601.3: an effect that stops spells from graveyards stops this one.</summary>
    [Theory]
    [InlineData("Grafdigger's Cage")]
    [InlineData("Drannith Magistrate")]
    public async Task CannotBeCastFromGraveyards(string stopper)
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        game.Place(game.Bob, stopper);
        game.AddMana(game.Alice, "{U}{5}");

        Offered(game, game.Alice, card).Should().BeFalse();
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeFalse();
    }

    /// <summary>CR 118.9a: a flashback given to the card is another way to cast it; neither replaces the other,
    /// and only harmonize taps a creature.</summary>
    [Fact]
    public async Task AGivenFlashbackIsASeparateWay_ThatTapsNothing()
    {
        using var game = new TestGame();
        var (card, _) = Whispering(game);
        var giant = Creature(game, "Hill Giant");
        card.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        game.AddMana(game.Alice, "{U}{2}");
        (KeywordLines.Offer(game, game.Alice).CastOptions ?? []).Where(o => o.CardInstanceId == card.InstanceId)
            .Select(o => o.Id).Should().BeEquivalentTo("harmonize", "flashback-granted");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{U}")),
            AdditionalCosts: [new HarmonizeTapCost(card, giant)]))).Should().BeFalse("the tap is a part of harmonize only");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{U}"))))).Should().BeTrue();
        giant.IsTapped.Should().BeFalse();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>What Venser returns goes where its own exit says (CR 400.3, 702.34a, 707.10a).</summary>
    [Theory]
    [InlineData("plain")]
    [InlineData("flashback")]
    [InlineData("copy")]
    [InlineData("uncounterable")]
    public async Task VenserReturnsASpell_ByTheRulesOfThatSpell(string which)
    {
        using var game = new TestGame();
        var name = which switch { "flashback" => "Think Twice", "uncounterable" => "Supreme Verdict", _ => "Divination" };
        var card = game.Place(game.Alice, name, which == "flashback" ? ZoneType.Graveyard : ZoneType.Hand);
        for (var i = 0; i < 3; i++)
        {
            game.Place(game.Alice, "Island", ZoneType.Library);
            game.Place(game.Bob, "Island", ZoneType.Library);
        }
        game.AddMana(game.Alice, which == "uncounterable" ? "{U}{1}{W}{W}" : "{U}{2}");
        (which == "flashback"
            ? await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
                AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("{2}{U}"))))
            : await game.CastAsync(game.Alice, card)).Should().BeTrue();
        var target = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        if (which == "copy")
        {
            using var scope = game.Game.EnterScope();
            Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack, target, game.Bob);
            target = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
            target.IsCopy.Should().BeTrue();
        }
        var venser = game.Place(game.Bob, "Venser, Shaper Savant", ZoneType.Hand);
        game.AddMana(game.Bob, "{U}{U}{2}");
        game.Script(game.Bob).QueueTargets([target]);
        (await game.CastAsync(game.Bob, venser)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(which switch
        {
            "flashback" => ZoneType.Exile,
            "copy" => ZoneType.Graveyard, // the copy ceased to exist, and the spell itself resolved
            _ => ZoneType.Hand,
        });
        if (which is "plain" or "uncounterable") game.Alice.Zones.Hand.GetCards().Should().ContainSingle(c => ReferenceEquals(c, card));
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty("neither the card nor a draw of the copy is there");
    }

    private static Card XSpell(TestGame game, int library = 10)
    {
        var definition = CardDefinition.Sorcery("Harmonize X proof", "{X}{R}{R}")
            .WithAbility(new HarmonizeDef("{X}{R}{R}"))
            .Spell(static _ => { }, new EffectDef.ExileTopForPlay(QuantityDef.AnnouncedX) { Expiry = ExilePlayExpiry.EndOfYourNextTurn })
            .Build();
        for (var i = 0; i < library; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Graveyard);
    }

    /// <summary>CR 601.2b, 601.2f: X is chosen with the creature already named, so the seat is told every X its
    /// power pays for, and the tapped creature's own mana is not counted.</summary>
    [Theory]
    [InlineData("Craw Wurm", "{R}{R}{1}", 7)]
    [InlineData("Craw Wurm", "{R}{R}", 6)]
    [InlineData("Elvish Mystic", "{R}{R}{1}", 2)] // one floating and one off for its power, not its {G} as well
    public async Task TheXASeatIsOffered_CountsTheTappedCreature(string creature, string pool, int most)
    {
        using var game = new TestGame();
        var card = XSpell(game);
        var tapped = Creature(game, creature);
        game.AddMana(game.Alice, pool);
        var seat = new RemoteAgent(game.Alice, id => id == card.InstanceId ? card : null);
        int? offered = null;
        game.SetAgent(game.Alice, new Watching(game.Script(game.Alice), _ => [tapped])
        {
            X = context =>
            {
                var asked = seat.ChooseXAsync(context, card);
                offered = seat.PendingPayload?.MaxX;
                seat.Submit(new Majik.Core.Api.Commands.ChooseXCommand(most) { PlayerId = game.Alice.Id });
                return asked;
            },
        });

        (await game.ActAsync(game.Alice, Harmonize(card, "{X}{R}{R}"))).Should().BeTrue();
        offered.Should().Be(most);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.SetAgent(game.Alice, game.Script(game.Alice));
        await game.ResolveAsync();
        game.Alice.Zones.Exile.GetCards().Count(c => c.Name == "Forest").Should().Be(most);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotTapsForX_AndChoosesTheXItsCreaturePaysFor(bool client)
    {
        using var game = new TestGame();
        const int library = 12;
        var card = XSpell(game, library);
        var wurm = Creature(game, "Craw Wurm");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        game.SetAgent(game.Alice, client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default", PrioritySearchEnabled: false))
            : new HeuristicBotAgent());

        (await game.ActAsync(game.Alice, Harmonize(card, "{X}{R}{R}"))).Should().BeTrue();
        await game.ResolveAsync();

        wurm.IsTapped.Should().BeTrue();
        (library - game.Alice.Zones.Library.GetCards().Count()).Should().Be(7, "{7}{R}{R} less 6 is three mana");
    }

    /// <summary>One bounded payment search for each creature, never one for sets of them, on boards where nothing
    /// pays: too little mana, no blue, or a Treasure too few beside an Aura that watches the board.</summary>
    [Theory]
    [InlineData("Grizzly Bears", "Treasure Token", 45)]
    [InlineData("Elvish Mystic", "Treasure Token", 45)]
    [InlineData("Elvish Mystic", "Forest", 0)]
    [InlineData("Grizzly Bears", "Treasure Token", 9, true)]
    [InlineData("Elvish Mystic", "Treasure Token", 50, true)]
    public void TheOffersPaymentSearch_StaysLinearInCreatures(string creature, string source, int taxes, bool glitters = false)
    {
        long States(int creatures)
        {
            using var game = new TestGame();
            var (card, _) = Whispering(game);
            for (var i = 0; i < creatures; i++) Creature(game, creature);
            for (var i = 0; i < 10; i++)
                if (source == "Treasure Token") Majik.Core.Tokens.TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
                else game.Place(game.Alice, source);
            for (var i = 0; i < taxes; i++) game.Place(game.Bob, "Sphere of Resistance");
            if (glitters)
            {
                // Its bonus counts the Treasures, so each one spent is a different board to the search.
                ((Permanent)game.Place(game.Alice, "All That Glitters")).AttachTo(Creature(game, "Grizzly Bears", game.Bob));
                Creature(game, "Whisperer of the Wilds").ClearSummoningSickness();
            }
            ManaPaymentResolver.ResetSearchStates();
            Offered(game, game.Alice, card).Should().BeFalse();
            var states = ManaPaymentResolver.SearchStatesTotal;
            output.WriteLine($"{creatures} {creature}, {source}{(glitters ? "+glitters" : "")}: {states} states");
            return states;
        }

        var few = States(10);
        States(40).Should().BeLessThanOrEqualTo(Math.Max(41 * 64, 20 * few), "a board four times as wide, checked once for each creature");
    }

    /// <summary>A person's seat casts it by its option, answers the creature prompt and the mana prompt, and the game is
    /// saved with the spell on the stack: the restored game has the same spell, tap and exile.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ASeatCastsItThroughTheFacade_AndASavedGameReplaysIt(int seats)
    {
        LiveTable Position()
        {
            var you = new Seat(Battlefield: ["Hill Giant", "Island", "Island", "Island"], Graveyard: [Whisper]);
            return seats switch
            {
                2 => LiveTable.Create(you, new Seat()),
                3 => LiveTable.Create(you, new Seat(), new Seat()),
                _ => LiveTable.Create(you, new Seat(), new Seat(), new Seat()),
            };
        }

        static bool OnTheStack(GameFacade facade) => facade.LiveStack.Count == 1;
        var table = Position();
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Graveyard, Whisper);
        GameSnapshot? cast = null;
        table.Observe = prompt =>
        {
            if (OnTheStack(facade) && prompt.ExpectedKinds.Contains(nameof(Majik.Core.Api.Commands.PassPriorityCommand)))
                cast ??= facade.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() =>
            new Majik.Core.Api.Commands.CastSpellCommand(card.InstanceId, [], null, null, "harmonize")), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Exile);
        table.Prompts.Should().ContainSingle(prompt => prompt.Label != null && prompt.Label.StartsWith("Harmonize", StringComparison.Ordinal));
        cast.Should().NotBeNull();
        using var restored = await GameFacade.FromSnapshot(cast!, () => Position().Facade).WaitAsync(HangGuard.Bound);
        restored.LiveStack.GetAll().OfType<Majik.Core.Spells.Spell>().Single().ExileWhenLeavesStack.Should().BeTrue();
        restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(permanent => permanent.IsTapped);
    }

    private sealed class Watching(ScriptedAgent script, Func<ChoiceRequest, IReadOnlyList<object>> answer)
        : StubAgent, IPlayerAgent
    {
        public Func<GameContext, Task<int>>? X { get; init; }

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct) =>
            X?.Invoke(context) ?? script.ChooseXAsync(context, source, ct);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct) =>
            Task.FromResult(answer(request));

        public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
            GameContext context, Majik.Core.Payments.PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
