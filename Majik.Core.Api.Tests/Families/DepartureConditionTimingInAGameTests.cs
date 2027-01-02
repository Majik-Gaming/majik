using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families;

public sealed class DepartureConditionTimingInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BasriCountsMarkedPermanentsOnceEachInOneBatch(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var basri = (Permanent)game.Place(game.Alice, "Basri's Lieutenant");
        var marked = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2, [CardSubtype.Bear]),
            game.Alice, game.Services.Zones);
        var unmarked = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        basri.Counters.Add(CounterType.PlusOnePlusOne, 2);
        marked.Counters.Add(CounterType.PlusOnePlusOne, 3);
        marked.Counters.Add(CounterType.MinusOneMinusOne, 1);
        var originals = new[] { basri.Ref, marked.Ref };

        DiesDrawProof.Kill(game, basri, marked, unmarked);

        var departures = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Select(ability => Assert.IsType<TriggeringObject.Departure>(ability.TriggeringObject).Object);
        Assert.Equal(originals.OrderBy(reference => reference.CardId), departures.OrderBy(reference => reference.CardId));
        await game.ResolveAsync();
        var knights = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        Assert.Equal(2, knights.Length);
        Assert.All(knights, knight =>
        {
            Assert.True(knight.IsToken && knight.HasSubtype(CardSubtype.Knight));
            Assert.Equal((2, 2), knight.PrintedPowerToughness);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlowflyMustAimAtTheOnlyCreatureEvenIfItIsFriendly(bool exileInstead)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        game.Place(game.Alice, "Blowfly Infestation");
        if (exileInstead) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var leaving = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var friendly = (Permanent)game.Place(game.Alice, "Hill Giant");
        leaving.Counters.Add(CounterType.MinusOneMinusOne, 1);
        var choices = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            choices++;
            Assert.Equal(friendly, Assert.Single(request.LegalCandidates));
            Assert.Equal(1, request.MinTargets);
            return [friendly];
        };

        DiesDrawProof.Kill(game, leaving);
        Assert.Equal(exileInstead ? ZoneType.Exile : ZoneType.Graveyard, leaving.Zone);
        await game.ResolveAsync();

        Assert.Equal(exileInstead ? 0 : 1, choices);
        Assert.Equal(exileInstead ? 0 : 1, friendly.Counters.Count(CounterType.MinusOneMinusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AManifestedLessonInTheSameBatchDoesNotSupplyTheFirstCheck(bool preexisting)
    {
        using var game = Table.New(atLeast: 4);
        var lesson = game.Place(game.Alice, "Introduction to Prophecy", ZoneType.Library);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Bob, "Reality Shift", "1U", bear);
        await game.ResolveAsync();
        var faceDown = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>());
        Assert.True(faceDown.IsFaceDown);
        if (preexisting) game.Place(game.Alice, "Introduction to Prophecy", ZoneType.Graveyard);
        var sentries = (Permanent)game.Place(game.Alice, "Walltop Sentries");

        DiesDrawProof.Kill(game, faceDown, sentries);

        Assert.Equal(ZoneType.Graveyard, lesson.Zone);
        Assert.Equal(preexisting ? 1 : 0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(preexisting ? 22 : 20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AStolenWatcherKeepsItsFiringControllerAndCanSeeAnOpponentsCardDie()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var third = game.Carol;
        var watcher = ScenarioKit.Steal(game, game.Alice, third, "Angelic Sleuth");
        var leaving = ScenarioKit.Steal(game, game.Bob, third, "Grizzly Bears");
        leaving.Counters.Add(CounterType.Charge, 1);

        DiesDrawProof.Kill(game, leaving);
        Assert.Contains(leaving, game.Bob.Zones.Graveyard.CardsView);
        var trigger = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Same(third, trigger.Controller);

        using (game.Game.EnterScope()) watcher.ChangeController(game.Alice);
        await game.ResolveAsync();

        Assert.Contains(third.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
    }

    [Fact]
    public async Task ReturningTheCardDoesNotChangeItsPastPowerOnTheStackOrInAFork()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var departed = (Permanent)game.Place(game.Alice, "Deathknell Berserker");
        var original = departed.Ref;
        departed.Counters.Add(CounterType.PlusOnePlusOne, 1);
        DiesDrawProof.Kill(game, departed);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(departed, ZoneType.Battlefield);
        Assert.NotEqual(original, departed.Ref);
        Assert.Equal(2, departed.GetEffectivePower());

        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        using (game.Game.EnterScope())
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, entry, game.Carol, game.Services.EventBus));

        foreach (var seed in new[] { 21, 31 })
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            Assert.All(fork.Game.Services.Stack.GetAll().OfType<TriggeredAbility>(),
                ability => Assert.Equal(original, ability.SourceObject));
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(1, Zombies(fork.Game.Players[0]));
            Assert.Equal(1, Zombies(fork.Game.Players[2]));
            Assert.Equal(2, stack.Count);
            Assert.Equal(0, Zombies(game.Alice));
        }

        await game.ResolveAsync();
        Assert.Equal(1, Zombies(game.Alice));
        Assert.Equal(1, Zombies(game.Carol));
    }

    private static int Zombies(Majik.Core.Players.Player player) => player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Count(card => card.IsToken && card.HasSubtype(CardSubtype.Zombie));

    [Theory]
    [InlineData("When this creature dies, if it had a +1/+1 counter on it, draw a card.",
        "When this creature dies, if it had a -1/-1 counter on it, draw a card.")]
    [InlineData("When this creature dies, if it had a +1/+1 counter on it, draw a card.",
        "When this creature dies, if it had no +1/+1 counters on it, draw a card.")]
    [InlineData("When this creature dies, if its power was 3 or greater, draw a card.",
        "When this creature dies, if its power was 2 or greater, draw a card.")]
    [InlineData("When this creature dies, if its power was 3 or greater, draw a card.",
        "When this creature dies, if its power was 3 or less, draw a card.")]
    public async Task AChangedCounterOrPowerPredicateFailsTheGameByAssertion(string expected, string changed)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await Assert.ThrowsAnyAsync<XunitException>(() => DepartureConditionCardGame.PlayFixture(game, Read(expected)!, Read(changed)!));
    }

    [Theory]
    [InlineData("When this creature enters, if it had counters on it, draw a card.")]
    [InlineData("When this creature enters or dies, if it had counters on it, draw a card.")]
    [InlineData("At the beginning of your upkeep, if it had counters on it, draw a card.")]
    [InlineData("Whenever one or more creatures you control die, if it had counters on it, draw a card.")]
    [InlineData("When this creature dies, if that creature had counters on it, draw a card.")]
    [InlineData("When this creature dies, if it had counters on it this turn, draw a card.")]
    public void ADeparturePredicateRequiresAnExactSingularDeparture(string words) => Assert.Null(Read(words));

    private static TriggeredAbilityDef? Read(string words) => Grammar.Engine.ReadLine<TriggeredAbilityDef>(
        words, new CardEntity { Name = "Fresh Departing Watcher", TypeLine = "Creature — Goblin", OracleText = words }, out _);
}
