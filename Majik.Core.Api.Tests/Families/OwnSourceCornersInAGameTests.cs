using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Permanents that tap, untap or return themselves: what happens when they leave, change hands or are copied
/// while the ability waits, and when each bot pays for them.</summary>
[Trait("NotAGuard", "plays the printed cards through the facade")]
[OwnCardRows("what happens when the source leaves, changes hands or is copied while its ability waits, and what each bot pays")]
public sealed class OwnSourceCornersInAGameTests
{
    // CR 603.4, 400.7, 400.3: a new object is not returned, and a stolen one goes to its owner.
    [Theory]
    [InlineData("Cactuar", "blink", ZoneType.Battlefield)]
    [InlineData("Cactuar", "steal", ZoneType.Hand)]
    [InlineData("Cactuar", "phase", ZoneType.Hand)]
    [InlineData("Cactuar", "gone", ZoneType.Graveyard)]
    [InlineData("Shatterskull Charger", "blink", ZoneType.Battlefield)]
    [InlineData("Shatterskull Charger", "steal", ZoneType.Hand)]
    [InlineData("Shatterskull Charger", "gone", ZoneType.Graveyard)]
    public async Task TheEndStepReturnFollowsTheSameObjectToItsOwner(string name, string change, ZoneType ends)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, name);
        game.Services.TurnState.ClearEntryHistory();
        var active = change == "steal" ? game.Bob : game.Alice;
        if (change == "steal") source.ChangeController(game.Bob);
        if (change == "phase")
        {
            source.SetPhasedStatus(new(game.Alice.Id));
            source.SetPhasedStatus(null);
        }
        game.SetTurn(active);
        var waiting = -1;
        game.Script(active).QueuePriorityAt(StepStateType.End, _ =>
        {
            waiting = game.Services.Stack.Count;
            if (change == "blink") Blink(game, source);
            if (change == "gone") game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(1, waiting);
        Assert.Equal(ends, source.Zone);
        Assert.Equal(ends == ZoneType.Hand, game.Alice.Zones.Hand.CardsView.Contains(source));
    }

    // CR 603.4: the condition is asked when the step begins, so losing the counter later is too late.
    [Fact]
    public async Task AChargerThatLosesItsCounterAfterTheStepBeganStays()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Shatterskull Charger");
        source.Counters.Add(CounterType.PlusOnePlusOne);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.Equal(0, game.Services.Stack.Count);
            source.Counters.Remove(CounterType.PlusOnePlusOne, 1);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheChargersKickerKeepsItInPlay(bool kicked)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Shatterskull Charger", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, kicked ? "3RR" : "1RR");
        Assert.True(kicked
            ? await game.ActAsync(game.Alice, new PriorityAction.CastSpell(source, [], AdditionalCosts: [PrintedCastCosts.Kicker(source)!]))
            : await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(kicked ? ZoneType.Battlefield : ZoneType.Hand, source.Zone);
    }

    // CR 603.4: the printed limit is asked at two and at three counters, on firing and again on resolution.
    [Theory]
    [InlineData(2, false, 3)]
    [InlineData(2, true, 3)]
    [InlineData(3, false, 3)]
    public async Task FewerThanThreePlusOneCountersStopsAtThree(int counters, bool anotherInResponse, int ends)
    {
        var frame = TriggerProductGame.Frame(
            "Whenever you cast a red spell, if this creature has fewer than three +1/+1 counters on it",
            "put a +1/+1 counter on this creature");
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice,
            DefinitionBuild.Build(CardDefinition.Creature("Fixture Source", "", 1, 1).WithAbility(frame).Build(), game.Alice));
        source.Counters.Add(CounterType.PlusOnePlusOne, counters);
        var spell = game.Place(game.Alice, "Raging Goblin", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Equal(counters < 3 ? 2 : 1, game.Services.Triggers.PendingCount + game.Services.Stack.Count);
        if (anotherInResponse) source.Counters.Add(CounterType.PlusOnePlusOne);
        await game.ResolveAsync();
        Assert.Equal(ends, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 603.6a, 603.2c, 111.7: each of two that enter together sees the other; a returned token ceases to exist.
    [Fact]
    public async Task TwoDrakesSeeEachOtherAndATokenCopyCeasesToExist()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, "Timid Drake", ZoneType.Hand);
        var second = game.Place(game.Bob, "Timid Drake", ZoneType.Hand);
        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            game.Services.Zones.MoveCard(second, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        }
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Contains(first, game.Alice.Zones.Hand.CardsView);
        Assert.Contains(second, game.Bob.Zones.Hand.CardsView);

        var third = (Permanent)game.Enter(game.Alice, "Timid Drake");
        game.Enter(game.Bob, "Glorious Anthem");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var copy = await BuildContextAurasInAGameTests.CopyToken(game, third);
        await game.ResolveAsync();
        Assert.Contains(third, game.Alice.Zones.Hand.CardsView);
        Assert.True(copy.IsPresentOnBattlefield);
        game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.False(copy.IsPresentOnBattlefield);
        Assert.DoesNotContain(copy, game.Alice.Zones.Hand.CardsView);
    }

    // CR 113.7a: the entry ability on the stack does not need its source.
    [Theory]
    [InlineData("Trial of Strength", "2G")]
    [InlineData("Trial of Zeal", "2R")]
    [InlineData("Trial of Knowledge", "3U")]
    [InlineData("Trial of Solidarity", "2W")]
    public async Task ATrialReturnedInAnswerToItsOwnEntryStillGivesTheEntry(string name, string mana)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var last = game.Players[3];
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        if (name == "Trial of Zeal") game.Script(game.Alice).OtherTargets = _ => [last];
        if (name == "Trial of Knowledge") game.Script(game.Alice).QueueFromHand(cards => cards.First(card => card.Name == "Island"));
        var trial = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var answered = false;
        for (var i = 0; i < 4; i++)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                if (!trial.IsPresentOnBattlefield || answered) return PriorityAction.Pass;
                answered = true;
                Assert.Equal(1, game.Services.Stack.Count);
                game.Enter(game.Bob, Cartouche(game.Bob));
                Assert.Equal(0, game.Services.Triggers.PendingCount);
                game.Enter(game.Alice, Cartouche(game.Alice));
                return PriorityAction.Pass;
            });
        Assert.True(await game.CastAsync(game.Alice, trial));
        await game.ResolveAsync();
        Assert.True(answered);
        Assert.Contains(trial, game.Alice.Zones.Hand.CardsView);
        switch (name)
        {
            case "Trial of Strength":
                Assert.Contains(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(),
                    made => made.IsToken && made.GetEffectivePower() == 4 && made.GetEffectiveToughness() == 2);
                break;
            case "Trial of Zeal":
                Assert.Equal((17, 20), (last.LifeTotal, game.Bob.LifeTotal));
                break;
            case "Trial of Knowledge":
                Assert.Equal((2, 1), (game.Alice.Zones.Library.Count, game.Alice.Zones.Graveyard.Count));
                break;
            default:
                Assert.Equal((4, 3), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));
                Assert.True(bear.HasEffectiveKeyword("Vigilance"));
                break;
        }
    }

    // CR 608.2c, 603.2e: protection first, then the tap; both only on the same object, and a tapped one doesn't become tapped.
    [Theory]
    [MemberData(nameof(ProtectedCases))]
    public async Task ProtectionComesBeforeTheTapAndBothNeedTheSameObject(string name, string change)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        game.Place(you, "Island", ZoneType.Hand);
        foreach (var who in new[] { you, game.Bob })
            game.Script(who).OtherTargets = request => request.LegalCandidates.OfType<Player>().Take(1).ToArray<object>();
        var fodder = await BuildContextAurasInAGameTests.CopyToken(game, (Permanent)game.Place(game.Bob, "Grizzly Bears"));
        var bystander = (Permanent)game.Place(you, "Hill Giant");
        for (var i = 0; i < 3; i++) game.Place(you, "Snow-Covered Forest");
        game.AddMana(you, "2BB");
        if (change == "tapped") source.Tap();
        await game.ResolveAsync();
        var keyword = name is "Dream Trawler" or "Prognostic Sphinx" ? "Hexproof" : "Indestructible";
        var tapped = new List<bool>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e =>
        {
            if (e.Permanent == source) tapped.Add(source.HasEffectiveKeyword(keyword));
        });
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        if (ability.Costs.OfType<ISacrificeChoiceCost>().Any()) game.Script(you).QueueFromBattlefield(fodder);
        Assert.True(await game.ActivateAsync(you, ability));
        if (change == "blink") Blink(game, source);
        if (change == "stolen") source.ChangeController(game.Bob);
        await game.ResolveAsync();
        var same = change != "blink";
        Assert.Equal((same, same), (source.HasEffectiveKeyword(keyword), source.IsTapped));
        Assert.Equal(change is "plain" or "stolen" ? new[] { true } : [], tapped);
        Assert.False(bystander.IsTapped);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.False(source.HasEffectiveKeyword(keyword));
    }

    public static TheoryData<string, string> ProtectedCases()
    {
        var cases = new TheoryData<string, string>();
        foreach (var name in Protected)
            foreach (var change in new[] { "plain", "tapped", "blink", "stolen" })
                cases.Add(name, change);
        return cases;
    }

    private static readonly string[] Protected =
    [
        "Dream Trawler", "Prognostic Sphinx", "Iron-Shield Elf", "Immersturm Predator", "Icehide Troll",
        "Necromancer's Familiar", "Popular Egotist", "Prosperity Tycoon", "Unrooted Ancestor", "Vanguard of the Rose",
    ];

    // Life is paid only to keep a card: not for a token, another player's card, the last life, or in answer to a bounce.
    [Theory]
    [MemberData(nameof(LifeCases))]
    public async Task EachBotPaysLifeForTheReturnOnlyToKeepItsCard(string name, bool clientBot, string answer, bool pays)
    {
        using var game = new TestGame(alice: new TestSeat(Life: answer == "last life" ? 1 : 20), carol: new(), dave: new());
        var you = game.Alice;
        var source = (Permanent)game.Place(answer == "borrowed" ? game.Bob : you, name);
        if (answer == "borrowed") source.ChangeController(you);
        if (answer == "token")
        {
            var original = source;
            source = await BuildContextAurasInAGameTests.CopyToken(game, original);
            // The Harpy's own entry may already have returned it.
            if (original.IsPresentOnBattlefield) game.Leave(original, ZoneType.Exile);
        }
        for (var i = 0; i < 3; i++) game.Place(you, "Swamp");
        var bot = Seat(game, clientBot);
        game.SetTurn(game.Bob);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        // The engine's bot counts only mana already in the pool.
        if (!clientBot) game.AddMana(you, "BB");
        game.Script(game.Bob).QueueTargets([source]);
        if (answer == "bounce trigger")
        {
            game.Enter(game.Bob, "Man-o'-War");
            game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
        }
        else
        {
            var (spell, mana) = answer switch { "steal" => ("Act of Treason", "2R"), "bounce" => ("Unsummon", "U"), _ => ("Murder", "1BB") };
            var card = game.Place(game.Bob, spell, ZoneType.Hand);
            game.AddMana(game.Bob, mana);
            Assert.True(await game.CastAsync(game.Bob, card));
        }
        Assert.Equal(1, game.Services.Stack.Count);
        var chosen = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (!pays)
        {
            Assert.IsType<PriorityAction.PassAction>(chosen);
            return;
        }
        Assert.Same(source, Assert.IsType<PriorityAction.ActivateAbility>(chosen).Ability.Source);
        Assert.True(await game.ActAsync(you, chosen));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.Contains(source, you.Zones.Hand.CardsView);
        Assert.Equal(19, you.LifeTotal);
    }

    public static TheoryData<string, bool, string, bool> LifeCases()
    {
        var cases = new TheoryData<string, bool, string, bool>();
        foreach (var name in new[] { "Cavern Harpy", "Foul Familiar" })
            foreach (var clientBot in new[] { false, true })
                foreach (var answer in new[] { "murder", "steal", "token", "borrowed", "last life", "bounce", "bounce trigger" })
                    cases.Add(name, clientBot, answer, answer is "murder" or "steal");
        return cases;
    }

    // CR 509.1a: untapping one creature is no gain when the price taps the blockers the bot needs.
    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(true, 0, false)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task ABotUntapsBenthicoreUnderAttackOnlyWithSpareBlockers(bool clientBot, int walls, bool untaps)
    {
        using var game = new TestGame(alice: new TestSeat(Life: 5));
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Benthicore");
        source.Tap();
        for (var i = 0; i < 2 + walls; i++)
            ((Permanent)game.Place(you, i < 2 ? "Merfolk of the Pearl Trident" : "Wall of Stone")).ClearSummoningSickness();
        var attackers = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Bob, "Hill Giant")).ToArray();
        var bot = Seat(game, clientBot);
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        LiveAttack.Declare(game.Bob, you, attackers);
        var chosen = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.Equal(untaps, chosen is PriorityAction.ActivateAbility activation && activation.Ability.Source == source);
    }

    private static IPlayerAgent Seat(TestGame game, bool clientBot)
    {
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 7, Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static void Blink(TestGame game, Permanent permanent)
    {
        game.Leave(permanent, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(permanent, ZoneType.Exile, ZoneType.Battlefield, permanent.Owner);
    }

    private static Permanent Cartouche(Player who) => (Permanent)DefinitionBuild.Build(
        CardDefinition.Enchantment("Fixture Cartouche", "{W}").WithSubtype(CardSubtype.Cartouche).Build(), who);
}
