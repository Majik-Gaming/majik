using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PhasingInTheUntapStepTests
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
    public async Task AWholeStepCanBeSkippedAndEachExtraStepRunsPhasing(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains"]));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(creature, UntapPhasing.Keyword));
        PhaseGroups.Apply([creature], []);
        var steps = game.Record<StepStartedEvent>();
        var arrivals = game.Record<PermanentPhasedInEvent>();
        var departures = game.Record<PermanentPhasedOutEvent>();
        UntapStepRestrictions.SkipNextStep(game.Alice);

        await game.RunTurnAsync(game.Alice, 1);
        Assert.True(creature.IsPhasedOut);
        Assert.DoesNotContain(steps, e => e.StepType == StepStateType.Untap);
        UntapStepRestrictions.AddStepAfterNextUntap(game.Alice);
        await game.RunTurnAsync(game.Alice);

        Assert.True(creature.IsPhasedOut);
        Assert.Equal(2, steps.Count(e => e.StepType == StepStateType.Untap));
        Assert.Equal(creature, Assert.Single(Assert.Single(arrivals).Permanents));
        Assert.Equal(creature, Assert.Single(Assert.Single(departures).Permanents));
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
}
