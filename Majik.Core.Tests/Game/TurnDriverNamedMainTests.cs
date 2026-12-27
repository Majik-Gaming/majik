using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Game;

public sealed class TurnDriverNamedMainTests
{
    private const StepStateType FirstMain = StepStateType.PreCombatMain;
    private const StepStateType Main = StepStateType.PostCombatMain;
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType End = StepStateType.End;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGrantDuringTheFirstMainRunsBeforeOrdinaryCombat(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = NewGame();
        var phases = new List<StepStateType>();
        var queue = game.Services.Registries.AdditionalCombats;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (Observed(e.StepType)) phases.Add(e.StepType);
            if (e.StepType == FirstMain) queue.EnqueueAdditional(followedByMainPhase: true);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([FirstMain, Combat, Main, Combat, Main, End], phases);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheSecondMainMayBeOrdinaryOrInserted(int seats, bool insertedSecondMain)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = NewGame();
        var queue = game.Services.Registries.AdditionalCombats;
        var phases = new List<StepStateType>();
        var combats = new List<long?>();
        var late = new List<long?>();
        long? booked = null, early = null, newest = null, nested = null, outsideMain = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (Observed(e.StepType)) phases.Add(e.StepType);
            if (e.StepType == StepStateType.Upkeep)
            {
                outsideMain = queue.EnqueueAfterThisMain();
                booked = queue.EnqueueAfterSecondMain();
            }
            if (e.StepType == FirstMain && insertedSecondMain) early = queue.EnqueueAfterThisMain();
            if (e.StepType == Combat)
            {
                combats.Add(queue.ActiveCombatGrantId);
                if (newest is not null && queue.ActiveCombatGrantId == newest)
                    queue.EnqueueAdditional();
            }
            if (e.StepType != Main) return;
            if (newest is null) newest = queue.EnqueueAfterSecondMain();
            else
            {
                late.Add(queue.EnqueueAfterSecondMain());
                if (nested is null) nested = queue.EnqueueAfterThisMain();
            }
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Null(outsideMain);
        Assert.NotNull(booked);
        Assert.NotNull(newest);
        Assert.NotNull(nested);
        Assert.All(late, grant => Assert.Null(grant));
        var nestedCombat = combats[2];
        Assert.NotNull(nestedCombat);
        Assert.DoesNotContain(nestedCombat, new[] { early, newest, nested, booked });
        if (insertedSecondMain)
        {
            Assert.NotNull(early);
            Assert.Equal([early, newest, nestedCombat, nested, booked, null], combats);
            Assert.Equal([FirstMain, Combat, Main, Combat, Combat, Main, Combat, Main, Combat, Main, Combat, Main, End], phases);
        }
        else
        {
            Assert.Equal([null, newest, nestedCombat, nested, booked], combats);
            Assert.Equal([FirstMain, Combat, Main, Combat, Combat, Main, Combat, Main, Combat, Main, End], phases);
        }
        Assert.Equal(0, queue.Pending);
    }

    [Theory]
    [InlineData(2, Combat)]
    [InlineData(2, Main)]
    [InlineData(4, Combat)]
    [InlineData(4, Main)]
    public async Task ACopyInsideAnInsertedPhaseReturnsToTheOrdinaryCombat(int seats, StepStateType copyAt)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = NewGame();
        var queue = game.Services.Registries.AdditionalCombats;
        var phases = new List<StepStateType>();
        SandboxGame? copy = null;
        long? first = null, second = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (Observed(e.StepType)) phases.Add(e.StepType);
            if (e.StepType == StepStateType.Upkeep) second = queue.EnqueueAfterSecondMain();
            if (e.StepType == FirstMain) first = queue.EnqueueAfterThisMain();
            if (e.StepType == copyAt)
                copy ??= SandboxGame.From(game.Players, new GameRandom(7),
                    _ => new DeterministicBotAgent(), game.Services.Stack, game.Services.TurnState);
        });

        await game.RunTurnAsync(game.Alice);
        Assert.Equal([FirstMain, Combat, Main, Combat, Main, Combat, Main, End], phases);
        Assert.NotNull(copy);
        Assert.NotNull(first);
        Assert.NotNull(second);
        var copiedQueue = copy.Game.Services.Registries.AdditionalCombats;
        Assert.Equal(copyAt == Combat ? first : null, copiedQueue.ActiveCombatGrantId);
        var copiedPhases = new List<StepStateType>();
        var copiedCombats = new List<long?>();
        copy.Bus.Subscribe<StepStartedEvent>(e =>
        {
            if (Observed(e.StepType)) copiedPhases.Add(e.StepType);
            if (e.StepType == Combat) copiedCombats.Add(copiedQueue.ActiveCombatGrantId);
        });

        await copy.ResumeAsync(copyAt.ToPhaseStateType(), copy.State.PlayerFor(game.Alice),
            turnNumber: 2, maxTurns: 2, within: copyAt);

        Assert.Equal(copyAt == Combat ? [Main, Combat, Main, Combat, Main, End] : [Combat, Main, Combat, Main, End],
            copiedPhases);
        Assert.Equal([second, null], copiedCombats);
        Assert.Equal(0, copiedQueue.Pending);
        Assert.Equal(0, queue.Pending);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingTheTurnBeforeItsSecondMainDiscardsBothKindsOfGrant(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = NewGame();
        var queue = game.Services.Registries.AdditionalCombats;
        var clock = game.Place(game.Alice, new Artifact("Stopwatch", "{0}"));
        var end = new ActivatedAbility(clock, game.Alice,
            effects: [new Effect("End the turn", context => EndPeriod.RunAsync(context, EndedPeriod.Turn))]);
        clock.AddAbility(end);
        game.Script(game.Alice).QueuePriorityAt(FirstMain, _ => new PriorityAction.ActivateAbility(end, []));
        var phases = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (Observed(e.StepType)) phases.Add(e.StepType);
            if (e.Player != game.Alice) return;
            if (e.StepType == StepStateType.Upkeep) queue.EnqueueAfterSecondMain();
            if (e.StepType == FirstMain) queue.EnqueueAfterThisMain();
        });

        await game.RunTurnAsync(game.Alice);
        Assert.Equal([FirstMain], phases);
        Assert.Equal(0, queue.Pending);

        phases.Clear();
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.Equal([FirstMain, Combat, Main, End], phases);
        Assert.Equal(0, queue.Pending);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ManaEmptiesAcrossEachBoundaryAndLoreAdvancesOnlyInTheFirstMain(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = NewGame();
        var queue = game.Services.Registries.AdditionalCombats;
        var print = EmbeddedCardRepository.Shared.GetByName("Urza's Saga")!.Print;
        var saga = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(print, game.Alice));
        var initialLore = saga.Counters.Count(CounterType.Lore);
        var pools = new List<int>();
        var lore = new List<int>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (!Observed(e.StepType)) return;
            pools.Add(game.Alice.ManaPool.Total);
            lore.Add(saga.Counters.Count(CounterType.Lore));
            if (e.StepType == FirstMain) queue.EnqueueAfterThisMain();
            game.Alice.AddManaToPool(ManaCost.Parse("{R}"), default, ManaDuration.Step);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([0, 0, 0, 0, 0, 0], pools);
        Assert.Equal([initialLore, .. Enumerable.Repeat(initialLore + 1, 5)], lore);
        Assert.Equal(initialLore + 1, saga.Counters.Count(CounterType.Lore));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task BothBotsAttackAgainAfterAureliasOncePerTurnUntap(int seats, bool clientBot)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = NewGame();
        var queue = game.Services.Registries.AdditionalCombats;
        var aurelia = (Permanent)game.Place(game.Alice, "Aurelia, the Warleader");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 7))
            : new HeuristicBotAgent());
        var combats = new List<long?>();
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == FirstMain) queue.EnqueueAfterThisMain();
            if (e.StepType == Combat) combats.Add(queue.ActiveCombatGrantId);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, combats.Count);
        Assert.NotNull(combats[0]);
        Assert.NotNull(combats[1]);
        Assert.NotEqual(combats[0], combats[1]);
        Assert.Null(combats[2]);
        Assert.Equal(3, attacks.Count(a => a.Attacker == aurelia));
        Assert.Equal(2, attacks.Count(a => a.Attacker == bear));
        Assert.False(mountain.IsTapped);
        Assert.Equal(0, queue.Pending);
    }

    [Fact]
    public async Task OneHundredPairsAtTheSameBoundaryAreDrainedNewestFirst()
    {
        using var game = NewGame();
        var queue = game.Services.Registries.AdditionalCombats;
        var booked = new List<long?>();
        var combats = new List<long?>();
        var mains = 0;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == FirstMain)
                for (var i = 0; i < 100; i++) booked.Add(queue.EnqueueAfterThisMain());
            if (e.StepType == Combat) combats.Add(queue.ActiveCombatGrantId);
            if (e.StepType == Main) mains++;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.DoesNotContain(null, booked);
        Assert.Equal(booked.AsEnumerable().Reverse().Append(null), combats);
        Assert.Equal(101, mains);
        Assert.Equal(0, queue.Pending);
    }

    private static TestGame NewGame()
    {
        var game = new TestGame();
        foreach (var player in game.Players)
            game.Place(player, "Mountain", ZoneType.Library);
        return game;
    }

    private static bool Observed(StepStateType step) => step is FirstMain or Main or Combat or End;
}
