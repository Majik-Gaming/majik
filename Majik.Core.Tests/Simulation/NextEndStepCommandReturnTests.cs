using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class NextEndStepCommandReturnTests
{
    [Theory]
    [InlineData("registered", false)]
    [InlineData("registered", true)]
    [InlineData("waiting", false)]
    [InlineData("waiting", true)]
    [InlineData("stacked", false)]
    [InlineData("stacked", true)]
    public async Task ForksKeepTheOccurrenceAndUseTheirOwnObjects(string stage, bool withStack)
    {
        using var live = new TestGame();
        var source = live.Place(live.Alice, Body("Return Beacon"));
        var originalSource = source.Ref;
        var context = Resolution(live, source) with { SourceObject = originalSource, SourceTransformsWhenTriggered = 2 };
        var body = await live.EnterAsync(live.Bob, Body("Wayfarer"));
        var entered = body.Ref;
        body.ChangeController(live.Alice);
        source.ChangeController(live.Bob);
        live.Leave(source, ZoneType.Graveyard);
        NextEndStep.ReturnToCommand(context, source, new(body, entered));
        var registration = Assert.Single(live.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>());
        var liveMoves = live.Record<CardMovedEvent>();

        live.SetTurn(live.Bob);
        var driver = live.Game.Drive(live.Players.ToDictionary(p => p, p => (IPlayerAgent)live.Script(p)), new GameRandom(18));
        using var scope = driver.Open();
        driver.SetPosition(live.Bob, 1, StepStateType.PostCombatMain);
        if (stage != "registered") driver.BeginStep(StepStateType.End);
        if (stage == "stacked") live.Services.Triggers.PutPendingTriggersOnStack(live.Bob);
        var entry = live.Services.Stack.TopEntryId;
        var original = entry is null
            ? Assert.IsType<DelayedTriggeredAbility>(Assert.Single(live.Services.Triggers.WaitingOrDelayed))
            : Assert.IsType<DelayedTriggeredAbility>(live.Services.Stack.Top);
        live.Services.Triggers.Registered.Contains(registration).Should().Be(stage == "registered");
        live.Services.Triggers.PendingCount.Should().Be(stage == "waiting" ? 1 : 0);

        using (var parent = new GameCopy(live, live.Bob, withStack: withStack))
        {
            using (var child = parent.Fork())
            {
                CheckOccurrence(child);
                var local = child.Of(parent.Of(body));
                await child.MoveAsync(local, ZoneType.Exile);
                await child.MoveAsync(local, ZoneType.Battlefield);
                await Resolve(child);
                local.Zone.Should().Be(ZoneType.Battlefield);
                local.Ref.Should().NotBe(entered);
            }

            CheckOccurrence(parent);
            var returned = new List<CardMovedEvent>();
            parent.Services.EventBus.Subscribe<CardMovedEvent>(e =>
            {
                if (e.ToZone == ZoneType.Command) returned.Add(e);
            });
            await Resolve(parent);
            returned.Should().ContainSingle().Which.ObjectThatLeft.Should().Be(entered);
            parent.Of(live.Bob).Zones.Command.GetCards().Should().ContainSingle().Which.Should().BeSameAs(parent.Of(body));
            parent.Of(live.Alice).Zones.Battlefield.GetCards().Should().NotContain(parent.Of(body));
        }

        liveMoves.Should().BeEmpty();
        body.Zone.Should().Be(ZoneType.Battlefield);
        if (stage == "registered") driver.BeginStep(StepStateType.End);
        await driver.PriorityRoundAsync();
        liveMoves.Should().ContainSingle(e => e.ToZone == ZoneType.Command).Which.ObjectThatLeft.Should().Be(entered);
        live.Bob.Zones.Command.GetCards().Should().ContainSingle().Which.Should().BeSameAs(body);

        void CheckOccurrence(GameCopy fork)
        {
            var state = fork.Sandbox.State;
            state.IsComplete.Should().BeTrue();
            fork.Services.Stack.TopEntryId.Should().Be(entry);
            var carried = entry is null
                ? Assert.IsType<DelayedTriggeredAbility>(Assert.Single(fork.Services.Triggers.WaitingOrDelayed))
                : Assert.IsType<DelayedTriggeredAbility>(fork.Services.Stack.Top);
            carried.Should().NotBeSameAs(original);
            (carried.Id, carried.Timestamp, carried.ReplayTriggerSlot, carried.CreationSource)
                .Should().Be((original.Id, original.Timestamp, original.ReplayTriggerSlot, ((ObjectRef?)originalSource, (int?)2)));
            carried.Program.Should().Be(original.Program);
            carried.Source.Should().BeSameAs(state.CardMap[source.InstanceId]);
            carried.Controller.Should().BeSameAs(fork.Game.Players[0]);
            carried.ExpiresAtCleanup.Should().BeFalse();
            var tracked = Assert.Single(carried.About.Named);
            tracked.Ref.Should().Be(entered);
            tracked.Current.Should().BeSameAs(state.CardMap[body.InstanceId]);
        }

        async Task Resolve(GameCopy fork)
        {
            if (stage == "registered") await fork.BeginStepAsync(StepStateType.End);
            else await fork.ResolveAsync();
            await fork.BeginStepAsync(StepStateType.Cleanup);
            await fork.BeginStepAsync(StepStateType.End);
            fork.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task RegistrationAfterEndBeginsWaitsThroughCleanupForAnotherPlayersEnd()
    {
        using var live = new TestGame(alice: new(Deck: ["Wastes"]), bob: new(Deck: ["Wastes"]));
        var source = live.Place(live.Alice, Body("Clockmaker"));
        var permanent = live.Place(live.Alice, Body("Courier"));
        var steps = live.Record<StepStartedEvent>();
        var fired = live.Record<TriggeredAbilityTriggeredEvent>();
        live.Script(live.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            Register(live, source, permanent);
            var registration = Assert.Single(live.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>());
            registration.IsTriggered(steps.Single(e => e.StepType == StepStateType.End)).Should().BeFalse();
            return PriorityAction.Pass;
        });

        await live.RunTurnAsync(live.Alice);
        fired.Should().BeEmpty();
        permanent.Zone.Should().Be(ZoneType.Battlefield);
        live.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().ContainSingle();

        await live.RunTurnAsync(live.Bob, turn: 3);
        var step = Assert.IsType<StepStartedEvent>(Assert.Single(fired).TriggeringEvent);
        step.StepType.Should().Be(StepStateType.End);
        step.Player.Should().BeSameAs(live.Bob);
        permanent.Zone.Should().Be(ZoneType.Command);
    }

    [Fact]
    public async Task ATransitionPastAnEndStepDoesNotConsumeTheReturn()
    {
        using var live = new TestGame(bob: new(Deck: ["Wastes"]));
        var source = live.Place(live.Alice, Body("Clockmaker"));
        var permanent = live.Place(live.Alice, Body("Courier"));
        var steps = live.Record<StepStartedEvent>();
        Register(live, source, permanent);

        await live.BeginStepAsync(StepStateType.Cleanup);
        steps.Should().NotContain(e => e.StepType == StepStateType.End);
        permanent.Zone.Should().Be(ZoneType.Battlefield);
        live.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().ContainSingle();

        await live.RunTurnAsync(live.Bob);
        steps.Should().ContainSingle(e => e.StepType == StepStateType.End);
        permanent.Zone.Should().Be(ZoneType.Command);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task CounterAndCopyOperateOnSeparateStackEntries(bool makeCopy, bool counter)
    {
        using var live = new TestGame();
        var source = live.Place(live.Alice, Body("Beacon"));
        var permanent = live.Place(live.Bob, Body("Courier"));
        var commandMoves = live.Record<CardMovedEvent>();
        Register(live, source, permanent);
        live.Script(live.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            var entry = Assert.IsType<StackEntry>(Assert.Single(live.Services.Stack.TargetableEntries()));
            if (makeCopy)
            {
                var copy = OntoTheStack.CopyDelayed(live.Services.Stack, entry, live.Bob, live.Services.EventBus);
                copy.Id.Should().NotBe(entry.Id);
                copy.Controller.Should().BeSameAs(live.Bob);
                copy.About.Named.Single().Ref.Should().Be(permanent.Ref);
                using var fork = new GameCopy(live);
                using var nested = fork.Fork();
                nested.Sandbox.State.IsComplete.Should().BeTrue();
                nested.Services.Stack.GetEntryIds().Should().Equal(live.Services.Stack.GetEntryIds());
            }
            if (counter) OracleSpellBinder.CounterSpell(live.Services.Stack, entry).Should().BeTrue();
            return PriorityAction.Pass;
        });

        await live.BeginStepAsync(StepStateType.End);
        using (var after = new GameCopy(live))
        {
            after.Sandbox.State.IsComplete.Should().BeTrue();
            await after.BeginStepAsync(StepStateType.End);
            after.Of(permanent).Zone.Should().Be(makeCopy ? ZoneType.Command : ZoneType.Battlefield);
        }
        await live.BeginStepAsync(StepStateType.End);
        commandMoves.Count(e => e.ToZone == ZoneType.Command).Should().Be(makeCopy ? 1 : 0);
        live.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    [Theory]
    [InlineData("creator", false)]
    [InlineData("creator", true)]
    [InlineData("owner", false)]
    [InlineData("temporary controller", false)]
    public async Task ConcessionRespectsTheDepartingPlayersRole(string role, bool stacked)
    {
        using var live = new TestGame(carol: new(), dave: new());
        var source = live.Place(live.Alice, Body("Beacon"));
        var permanent = live.Place(live.Bob, Body("Courier"));
        live.Services.Effects.Register(ControlEffects.Gain(permanent, live.Carol));
        permanent.Controller.Should().BeSameAs(live.Carol);
        Register(live, source, permanent);
        var moves = live.Record<CardMovedEvent>();
        var departing = role switch { "creator" => live.Alice, "owner" => live.Bob, _ => live.Carol };
        if (stacked)
            live.Script(live.Alice).QueuePriorityAt(StepStateType.End, _ =>
            {
                live.Services.Stack.Count.Should().Be(1);
                live.Game.Leave(departing, LeaveReason.Conceded);
                return PriorityAction.Pass;
            });
        else
            live.Game.Leave(departing, LeaveReason.Conceded);

        await live.BeginStepAsync(StepStateType.End);
        var returns = moves.Where(e => e.ToZone == ZoneType.Command);
        if (role == "temporary controller")
        {
            returns.Should().ContainSingle().Which.LkiController.Should().BeSameAs(live.Bob);
            live.Bob.Zones.Command.GetCards().Should().ContainSingle().Which.Should().BeSameAs(permanent);
        }
        else
        {
            returns.Should().BeEmpty();
            permanent.Zone.Should().Be(role == "owner" ? ZoneType.None : ZoneType.Battlefield);
        }
        live.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    [Fact]
    public async Task CommandReturnUsesReplacementsAndCannotReturnTheNextIncarnation()
    {
        using var live = new TestGame();
        var source = live.Place(live.Alice, Body("Beacon"));
        var permanent = live.Place(live.Bob, Body("Courier"));
        Register(live, source, permanent);
        var applications = 0;
        live.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, permanent) && intent.ToZone == ZoneType.Command,
            (intent, _) => { applications++; return intent with { ToZone = ZoneType.Exile }; }));

        await live.BeginStepAsync(StepStateType.End);
        permanent.Zone.Should().Be(ZoneType.Exile);
        live.Services.Zones.MoveCard(permanent, ZoneType.Exile, ZoneType.Battlefield);
        await live.BeginStepAsync(StepStateType.End);
        permanent.Zone.Should().Be(ZoneType.Battlefield);
        applications.Should().Be(1);
    }

    [Fact]
    public async Task AFullBatchMovesEachSurvivingIncarnationExactlyOnce()
    {
        using var live = new TestGame();
        var source = live.Place(live.Alice, Body("Beacon"));
        var moves = live.Record<CardMovedEvent>();
        var expected = new List<ObjectRef>();
        for (var i = 0; i < 100; i++)
        {
            var body = live.Place(live.Bob, Body("Courier"));
            Register(live, source, body);
            if (i % 4 == 0)
            {
                live.Leave(body, ZoneType.Exile);
                live.Services.Zones.MoveCard(body, ZoneType.Exile, ZoneType.Battlefield);
            }
            else
                expected.Add(body.Ref);
        }

        await live.BeginStepAsync(StepStateType.End);
        moves.Where(e => e.ToZone == ZoneType.Command).Select(e => e.ObjectThatLeft)
            .Should().BeEquivalentTo(expected.Select(reference => (ObjectRef?)reference));
        live.Bob.Zones.Battlefield.GetCards().Should().HaveCount(25);
        live.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
    }

    private static Creature Body(string name) => new(name, "{2}", 2, 2);

    private static ResolutionContext Resolution(TestGame live, Card source) =>
        ResolutionContext.For(live.Alice, null, live.Context(), chosenTargets: null, sourceCard: source);

    private static void Register(TestGame live, Card source, Card permanent) =>
        NextEndStep.ReturnToCommand(Resolution(live, source), source, new(permanent, permanent.Ref));
}
