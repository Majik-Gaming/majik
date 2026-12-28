using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

public sealed class PhasingInTheUntapStepTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APhasedCreatureReturnsAndUntapsInItsControllersNextStep(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var original = creature.Ref;
        creature.Tap();
        creature.Counters.Add(CounterType.PlusOnePlusOne);
        PhaseGroups.Apply([creature], []);
        var arrivals = game.Record<PermanentPhasedInEvent>();
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(original, creature.Ref);
        Assert.Equal(1, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(creature, Assert.Single(Assert.Single(arrivals).Permanents));
        Assert.False(creature.IsTapped);
        Assert.DoesNotContain(moves, move => ReferenceEquals(move.Card, creature));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOpponentsAuraReturnsWithItsHost(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(creature);
        PhaseGroups.Apply([creature], []);

        await game.RunTurnAsync(game.Bob);
        Assert.True(aura.IsPhasedOut);
        await game.RunTurnAsync(game.Alice, 3);

        Assert.True(aura.IsPresentOnBattlefield);
        Assert.Same(creature, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatEnteredOnTheOpponentsTurnCanAttackAfterReturning(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        Permanent? creature = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
        {
            creature = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
            Assert.True(creature.HasSummoningSickness);
            PhaseGroups.Apply([creature], []);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob, 1);
        Assert.NotNull(creature);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(creature, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothDirectionsCommitBeforeDayNightUntapAndUpkeepPriority(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        await game.RunTurnAsync(game.Bob, 1);
        game.Game.DayNight.BecomeDay();
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Pacifism");
        aura.AttachTo(creature);
        creature.Tap();
        PhaseGroups.Apply([aura], []);
        PhaseGroups.Apply([creature], []);
        var leaving = (Permanent)game.Place(game.Alice, "Hill Giant");
        leaving.AddAbility(new KeywordAbility(UntapPhasing.Keyword, leaving, game.Alice));
        leaving.AddAbility(new KeywordAbility(UntapPhasing.Keyword, leaving, game.Alice));
        var attached = (Permanent)game.Place(game.Bob, "Bonesplitter");
        attached.AttachTo(leaving);

        var events = new List<string>();
        var watcher = new TriggeredAbility(leaving, game.Alice,
            new EventTriggerCondition<PermanentPhasedOutEvent>((e, _) =>
                e.Objects.Contains(leaving.Ref) && creature.IsPhasedOut && aura.IsPhasedOut),
            effects: [Fx.Inline("gain 2", () => Fx.GainLife(game.Alice, 2))]);
        game.Services.Triggers.RegisterTriggeredAbility(watcher);
        game.Services.EventBus.Subscribe<PermanentPhasedOutEvent>(_ =>
            events.Add(creature.IsPresentOnBattlefield && aura.AttachedTo == creature ? "out" : "partial"));
        game.Services.EventBus.Subscribe<PermanentPhasedInEvent>(_ =>
            events.Add(leaving.IsPhasedOut && attached.IsPhasedOut ? "in" : "partial"));
        game.Services.EventBus.Subscribe<DayNightChangedEvent>(_ => events.Add("night"));
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
        {
            if (ReferenceEquals(e.Permanent, creature)) events.Add("untap");
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            events.Add("upkeep");
            Assert.Single(game.Services.Stack.GetAll());
            Assert.Equal(20, game.Alice.LifeTotal);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(["out", "in", "night", "untap", "upkeep"], events);
        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Same(creature, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AReturningCreatureObservesOnlyUntapRestrictionsStillInForce(int seats, bool expires)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        creature.Tap();
        if (expires)
            UntapStepRestrictions.SkipNextUntapStepOf(creature, game.Bob);
        else
            UntapStepRestrictions.SkipNextUntapStepOf(creature, game.Alice);
        PhaseGroups.Apply([creature], []);
        await game.RunTurnAsync(game.Bob, 1);

        await game.RunTurnAsync(game.Alice);

        Assert.True(creature.IsPresentOnBattlefield);
        Assert.Equal(!expires, creature.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StolenObjectsReturnOnTheirRecordedSeatAfterControlReverts(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Pacifism");
        aura.AttachTo(creature);
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(creature, game.Bob));
        PhaseGroups.Apply([creature], []);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Alice, creature.Controller);
        Assert.Equal(game.Bob.Id, creature.Phasing?.ReturnControllerId);

        await game.RunTurnAsync(game.Alice, 1);
        Assert.True(creature.IsPhasedOut);
        await game.RunTurnAsync(game.Bob);

        Assert.Same(game.Alice, creature.Controller);
        Assert.Same(creature, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASkippedUntapStepPhasesNothingInOrOut(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains", "Plains"]));
        var away = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var there = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(away, UntapPhasing.Keyword));
        game.Services.Effects.Register(AbilityEffects.Grant(there, UntapPhasing.Keyword));
        PhaseGroups.Apply([away], []);
        var steps = game.Record<StepStartedEvent>();
        // CR 614.10a: two effects skip two untap steps.
        UntapStepRestrictions.SkipNextStep(game.Alice);
        UntapStepRestrictions.SkipNextStep(game.Alice);

        for (var turn = 1; turn <= 2; turn++)
        {
            await game.RunTurnAsync(game.Alice, turn);
            Assert.True(away.IsPhasedOut);
            Assert.True(there.IsPresentOnBattlefield);
            Assert.False(there.HasSummoningSickness);
            Assert.DoesNotContain(steps, e => e.StepType == StepStateType.Untap);
        }

        await game.RunTurnAsync(game.Alice, 3);

        Assert.Single(steps, e => e.StepType == StepStateType.Untap);
        Assert.True(away.IsPresentOnBattlefield);
        Assert.True(there.IsPhasedOut);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureKeptThroughItsControllersTurnWhileAwayHasNoSummoningSickness(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(creature, game.Bob));
        PhaseGroups.Apply([creature], []);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.True(creature.HasSummoningSickness);
        await game.RunTurnAsync(game.Alice, 1);

        await game.RunTurnAsync(game.Bob);

        // CR 302.6, 702.26d: Alice has controlled it since before her turn began.
        Assert.True(creature.IsPresentOnBattlefield);
        Assert.Same(game.Alice, creature.Controller);
        Assert.False(creature.HasSummoningSickness);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADayboundCreatureReturnsBeforeItBecomesNight(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]), bob: new(Deck: ["Island"]));
        var creature = (Permanent)game.Enter(game.Alice, "Graveyard Trespasser");
        PhaseGroups.Apply([creature], []);
        await game.RunTurnAsync(game.Bob, 1);
        Assert.True(game.Game.DayNight.IsDay);
        var events = new List<string>();
        game.Services.EventBus.Subscribe<PermanentPhasedInEvent>(_ => events.Add(game.Game.DayNight.IsDay ? "in by day" : "in by night"));
        game.Services.EventBus.Subscribe<PermanentFaceChanged>(_ => events.Add("turned"));
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => { if (e.StepType == StepStateType.Upkeep) events.Add("upkeep"); });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(["in by day", "turned", "upkeep"], events);
        Assert.True(creature.MdfcState!.IsBackFace);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADayboundCreatureThatMissedNightfallTurnsBeforeTheUpkeep(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var creature = (Permanent)game.Enter(game.Alice, "Graveyard Trespasser");
        PhaseGroups.Apply([creature], []);
        game.Game.DayNight.BecomeNight();
        Assert.False(creature.MdfcState!.IsBackFace);
        bool? turnedAtUpkeep = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.Upkeep) turnedAtUpkeep = creature.MdfcState.IsBackFace;
        });

        await game.RunTurnAsync(game.Alice);

        // CR 702.145c: at once, not as a state-based action.
        Assert.True(turnedAtUpkeep);
        Assert.Equal(1, creature.MdfcState.TransformCount);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DepartedSeatsReturnOnTheFirstActualUntapPastTheirTurn(int seats, bool skipFirst)
    {
        using var size = TestGame.AtLeastSeats(seats);
        var deck = new TestSeat(Deck: ["Plains", "Plains", "Plains"]);
        using var game = new TestGame(deck, deck, deck, dave: seats == 4 ? deck : null);
        var leaving = game.Players[seats - 2];
        var successor = game.Players[seats - 1];
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(creature, leaving));
        PhaseGroups.Apply([creature], []);
        game.Services.Effects.ExpireEndOfTurn();
        var conceded = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await conceded;
        Assert.True(creature.IsPhasedOut);
        if (skipFirst) UntapStepRestrictions.SkipNextStep(successor);
        game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        var starts = game.Record<TurnStartedEvent>();
        var returnTurns = new List<int>();
        game.Services.EventBus.Subscribe<PermanentPhasedInEvent>(_ => returnTurns.Add(game.Game.TurnNumber));

        await game.PlayOnAsync(game.Alice, 1, seats + 1);

        Assert.Same(game.Alice, starts[0].Player);
        var expected = skipFirst ? game.Alice : successor;
        var returnTurn = Assert.Single(returnTurns);
        Assert.Same(expected, Assert.Single(starts, e => e.TurnNumber == returnTurn).Player);
        Assert.Equal(skipFirst ? seats + 1 : seats, returnTurn);
        Assert.True(creature.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhasingUsesTheCopiedKeywordAndHonorsAbilityRemoval(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var original = (Permanent)game.Place(game.Bob, "Hill Giant");
        original.AddAbility(new KeywordAbility(UntapPhasing.Keyword, original, game.Bob));
        var copy = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        var stripped = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        stripped.AddAbility(new KeywordAbility(UntapPhasing.Keyword, stripped, game.Alice));
        game.Services.Effects.Register(AbilityEffects.LoseAll(stripped));
        var departures = game.Record<PermanentPhasedOutEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(copy, Assert.Single(Assert.Single(departures).Permanents));
        Assert.True(copy.IsPhasedOut);
        Assert.True(stripped.IsPresentOnBattlefield);
        Assert.True(original.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReturningLandDoesNotCauseLandfall(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var land = (Permanent)game.Place(game.Alice, "Forest");
        game.Enter(game.Alice, "Tireless Tracker");
        PhaseGroups.Apply([land], []);

        await game.RunTurnAsync(game.Alice);

        Assert.True(land.IsPresentOnBattlefield);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, IsClue);
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, IsClue);

        static bool IsClue(ICard card) => CurrentCharacteristics.HasSubtype(card, Majik.Core.Cards.Types.CardSubtype.Clue);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReturningCreatureOnlyJoinsEffectsThatStillSelectNewObjects(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var creature = (Creature)game.Place(game.Alice, "Grizzly Bears");
        PhaseGroups.Apply([creature], []);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(creature, 5, 5));
        game.Enter(game.Alice, "Glorious Anthem");
        var powerAtUpkeep = 0;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            powerAtUpkeep = creature.Power;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, powerAtUpkeep);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AReturnDueAfterASkippedUntapStaysDueInAFork(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        var deck = new TestSeat(Deck: ["Plains", "Plains"]);
        using var game = new TestGame(deck, deck, deck, dave: seats == 4 ? deck : null);
        var leaving = game.Players[seats - 2];
        var successor = game.Players[seats - 1];
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(creature, leaving));
        PhaseGroups.Apply([creature], []);
        game.Services.Effects.ExpireEndOfTurn();
        var conceded = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await conceded;
        UntapStepRestrictions.SkipNextStep(successor);
        await game.PlayOnAsync(game.Alice, 1, seats - 1);
        Assert.True(creature.IsPhasedOut);

        var fork = SandboxGame.From(game.Players, new GameRandom(70),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var clone = Assert.IsAssignableFrom<Permanent>(fork.Game.TryGetRetained(creature.Ref));
        await fork.ResumeAsync(PhaseStateType.PostCombatMain, fork.State.Players[seats - 1], seats - 1, seats);

        Assert.True(clone.IsPresentOnBattlefield);
        Assert.True(creature.IsPhasedOut);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 100)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 100)]
    public void AnOrdinaryUntapAddsNoAllocationsToAnEqualPosition(int seats, int permanents)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 71);
        for (var i = 0; i < permanents; i++)
        {
            var own = (Permanent)game.Place(game.Alice, "Forest");
            var opponent = (Permanent)game.Place(game.Bob, "Island");
            if (i == 0) CopyEffects.RegisterCopy(game.Services.Effects, own, opponent);
        }
        game.Place(game.Bob, "Glorious Anthem");
        var before = Fingerprint();
        UntapPhasing.Apply(game.Alice, game.Players, null, game.Services.Effects);

        var allocatedAt = GC.GetAllocatedBytesForCurrentThread();
        var inspected = UntapPhasing.Apply(game.Alice, game.Players, null, game.Services.Effects);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedAt;

        Assert.Equal(before, Fingerprint());
        Assert.Equal(permanents, inspected);
        Assert.Equal(0, allocated);
        output.WriteLine($"{seats} seats, {inspected} retained entries read, {allocated} bytes allocated.");

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayRecreatesTheSameGroupBeforeAndAfterItsUntapStep(int seats)
    {
        const int seed = 52;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var cancellation = new CancellationTokenSource();
        using var original = Position();
        var host = (Permanent)Assert.Single(original.Alice.Zones.Battlefield.CardsView);
        var equipment = (Permanent)Assert.Single(original.Bob.Zones.Battlefield.CardsView);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: seats, rng: new GameRandom(seed), ct: cancellation.Token);

        var savedWhileAway = false;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && savedWhileAway != host.IsPhasedOut)
            {
                using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position, ct: cancellation.Token)
                    .WaitAsync(HangGuard.Bound);
                var copy = Assert.IsAssignableFrom<Permanent>(replay.Game.TryGetRetained(host.Ref));
                var gear = Assert.IsAssignableFrom<Permanent>(replay.Game.TryGetRetained(equipment.Ref));
                Assert.Equal(host.Phasing, copy.Phasing);
                Assert.Equal(equipment.Phasing, gear.Phasing);
                Assert.Same(copy, gear.RetainedAttachedTo);
                Assert.Equal(Fingerprint(original), Fingerprint(replay));

                if (savedWhileAway)
                {
                    Assert.Same(copy, gear.AttachedTo);
                    Assert.False(copy.IsTapped);
                    Assert.Equal(1, copy.Counters.Count(CounterType.PlusOnePlusOne));
                    break;
                }
                savedWhileAway = true;
            }

            await original.SubmitAsync(SnapshotReplayTests.NextCommand(original, prompt) with { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);
        }
        cancellation.Cancel();

        GameFacade Position()
        {
            var alice = new Seat(Battlefield: ["Grizzly Bears"]);
            var bob = new Seat(Battlefield: ["Bonesplitter"]);
            var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            var creature = (Permanent)Assert.Single(table.Alice.Zones.Battlefield.CardsView);
            var gear = (Permanent)Assert.Single(table.Bob.Zones.Battlefield.CardsView);
            gear.AttachTo(creature);
            creature.Tap();
            creature.Counters.Add(CounterType.PlusOnePlusOne);
            table.Facade.EventBus.Subscribe<TurnStartedEvent>(e =>
            {
                if (e.TurnNumber == 1) PhaseGroups.Apply([creature], []);
            });
            return table.Facade;
        }

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
    }
}
