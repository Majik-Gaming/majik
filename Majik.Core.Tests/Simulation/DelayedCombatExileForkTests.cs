using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class DelayedCombatExileForkTests
{
    [Theory]
    [InlineData("Geist of Saint Traft", "Angel Token", true)]
    [InlineData("Geist of Saint Traft", "Angel Token", false)]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan", true)]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan", false)]
    public async Task AttackingTokenIsExiledIndependentlyAfterForkingAtDeclareBlockers(
        string card, string token, bool supplied)
    {
        using var live = new TestGame(alice: new(Deck: ["Island"]));
        var source = AttackWith(live, card);
        var liveExiles = ObserveExiles(live.Services.EventBus);
        ObjectRef? tokenRef = null;
        live.Script(live.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var body = Token(live.Alice, token);
            tokenRef = body.Ref;
            var registration = Assert.IsType<DelayedTriggeredAbility>(live.Services.Triggers.WaitingOrDelayed.Single());
            // Even a change of control followed by a zone change preserves the source and creator (CR 603.7d).
            var sourceObject = source.Ref;
            source.ChangeController(live.Bob);
            live.Leave(source, ZoneType.Graveyard);

            CheckForks(live, registration, sourceObject, body, supplied, entry: null, registered: true);

            body.Zone.Should().Be(ZoneType.Battlefield);
            liveExiles.Should().BeEmpty();
            return PriorityAction.Pass;
        });

        await live.RunTurnAsync(live.Alice);

        tokenRef.Should().NotBeNull();
        liveExiles.Should().ContainSingle().Which.ObjectThatLeft.Should().Be(tokenRef);
    }

    [Theory]
    [InlineData("Geist of Saint Traft", "Angel Token", false, false)]
    [InlineData("Geist of Saint Traft", "Angel Token", false, true)]
    [InlineData("Geist of Saint Traft", "Angel Token", true, false)]
    [InlineData("Geist of Saint Traft", "Angel Token", true, true)]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan", false, false)]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan", false, true)]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan", true, false)]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan", true, true)]
    public async Task EndOfCombatFiringIsCarriedAtItsExactBoundary(string card, string token, bool supplied, bool stacked)
    {
        using var live = new TestGame(alice: new(Deck: ["Island"]));
        var source = AttackWith(live, card);
        var sourceObject = source.Ref;
        var liveExiles = ObserveExiles(live.Services.EventBus);
        ObjectRef? named = null;

        void Check(DelayedTriggeredAbility firing, Guid? entry)
        {
            var body = Token(live.Alice, token);
            named = body.Ref;
            // A consumed registration cannot appear as well as its pending or stacked firing.
            live.Services.Triggers.Registered.Should().NotContain(firing);
            live.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
            CheckForks(live, firing, sourceObject, body, supplied, entry, registered: false);
            body.Zone.Should().Be(ZoneType.Battlefield);
            liveExiles.Should().BeEmpty();
        }

        if (stacked)
            live.Script(live.Alice).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
            {
                Check(Assert.IsType<DelayedTriggeredAbility>(live.Services.Stack.Top), live.Services.Stack.TopEntryId);
                return PriorityAction.Pass;
            });
        else
            live.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
            {
                if (e.Ability is DelayedTriggeredAbility delayed) Check(delayed, entry: null);
            });

        await live.RunTurnAsync(live.Alice);

        named.Should().NotBeNull();
        liveExiles.Should().ContainSingle().Which.ObjectThatLeft.Should().Be(named);
    }

    [Fact]
    public async Task ACounteredFiringCannotExileTheTokenInAnotherCombat()
    {
        using var live = new TestGame(alice: new(Deck: ["Island"]));
        AttackWith(live, "Geist of Saint Traft");
        var counter = (Card)live.Place(live.Bob, "Tale's End", ZoneType.Hand);
        var observed = false;
        live.Script(live.Alice).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            var angel = Token(live.Alice, "Angel Token");
            using var fork = new GameCopy(live, step: StepStateType.EndOfCombat);
            var target = Assert.IsType<DelayedTriggeredAbility>(fork.Services.Stack.Top);
            StartingMana.AddManaToPool(fork.Of(live.Bob), Majik.Core.ValueObjects.ManaCost.Parse("1U"));
            fork.Script(live.Bob).QueueTargets([target]);
            var exiles = ObserveExiles(fork.Services.EventBus);
            Task.Run(async () =>
            {
                (await fork.ActAsync(live.Bob, new PriorityAction.CastSpell(fork.Of(counter), []))).Should().BeTrue();
                await fork.ResolveAsync();
                await fork.BeginStepAsync(StepStateType.BeginningOfCombat);
                await fork.BeginStepAsync(StepStateType.EndOfCombat);
            }).GetAwaiter().GetResult();
            fork.Services.Stack.Count.Should().Be(0);
            exiles.Should().BeEmpty();
            fork.Of(angel).Zone.Should().Be(ZoneType.Battlefield);
            observed = true;
            return PriorityAction.Pass;
        });

        await live.RunTurnAsync(live.Alice);

        observed.Should().BeTrue();
        live.Alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Angel Token");
    }

    [Fact]
    public async Task BulkExileRespectsTheCreationFenceAndTheExactSurvivingIncarnations()
    {
        using var live = new TestGame();
        using var scope = live.Game.EnterScope();
        var source = (Card)live.Place(live.Alice, "Grizzly Bears");
        var survivor = (Card)live.Place(live.Alice, "Forest");
        var secondSurvivor = (Card)live.Place(live.Bob, "Plains");
        var gone = (Card)live.Place(live.Alice, "Mountain");
        var blink = (Card)live.Place(live.Alice, "Island");
        var oldStep = new StepStartedEvent(StepStateType.EndOfCombat, live.Alice);
        var resolution = ResolutionContext.For(live.Alice, null, live.Context(), chosenTargets: null, sourceCard: source);
        var named = About.Objects(gone, survivor, blink, secondSurvivor);
        live.Leave(blink, ZoneType.Exile);
        live.Services.Zones.MoveCard(blink, ZoneType.Exile, ZoneType.Battlefield);
        EndOfCombat.Exile(resolution, source, live.Alice, live.Services.Triggers, named);
        var expires = new TriggerProgram.EndOfCombatExileProgram(LogicalClockScope.Current.NextTimestamp(), "Exile this turn")
            .Build(new DelayedObjectOperands(source, About.Objects(blink), (source.Ref, null), ExpiresAtCleanup: true),
                live.Alice, identity: null);
        live.Services.Triggers.RegisterDelayed(expires);
        live.Leave(gone, ZoneType.Graveyard);
        using var fork = new GameCopy(live);
        var exiles = ObserveExiles(fork.Services.EventBus);
        // A step occurrence made before the registration cannot consume it, even in the copy.
        fork.Services.EventBus.Publish(oldStep);
        fork.Services.Triggers.PendingCount.Should().Be(0);
        var restored = fork.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().ToArray();
        restored.Select(a => a.Id).Should().Equal(live.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Select(a => a.Id));
        restored[1].ExpiresAtCleanup.Should().BeTrue();
        fork.Services.Triggers.ExpireTurnScopedDelayedTriggers();
        fork.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().Equal(restored[0]);
        live.Services.Triggers.Registered.Should().Contain(expires);

        await fork.BeginStepAsync(StepStateType.EndOfCombat);

        exiles.Select(e => e.Card).Should().Equal(fork.Of(survivor), fork.Of(secondSurvivor));
        fork.Of(gone).Zone.Should().Be(ZoneType.Graveyard);
        fork.Of(blink).Zone.Should().Be(ZoneType.Battlefield);
        survivor.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void AChildKeepsOmittedDelayedRegistrationsAtTheirOriginalOrdinals()
    {
        using var foreign = new TestGame(seed: 227);
        var unmappable = foreign.Place(foreign.Alice, "Forest");
        using var live = new TestGame();
        using var scope = live.Game.EnterScope();
        var source = live.Place(live.Alice, "Grizzly Bears");
        var candidate = live.Place(live.Alice, "Forest");
        var resolution = ResolutionContext.For(live.Alice, null, live.Context(), chosenTargets: null, sourceCard: source);
        var unsupported = new DelayedTriggeredAbility(source, live.Alice,
            new EventTriggerCondition<StepStartedEvent>((_, _) => false), About.NoObject);
        live.Services.Triggers.RegisterDelayed(unsupported);
        EndOfCombat.Exile(resolution, source, live.Alice, live.Services.Triggers, About.Objects(candidate));
        EndOfCombat.Exile(resolution, source, live.Alice, live.Services.Triggers, About.Objects(unmappable));
        var registered = live.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().ToArray();
        var expected = new TriggerOccurrenceIssue[]
        {
            new(TriggerOccurrenceLocation.DelayedRegistration, 0, unsupported.Id, null, StackCopyReason.UnsupportedTrigger),
            new(TriggerOccurrenceLocation.DelayedRegistration, 2, registered[2].Id, null, StackCopyReason.UnmappedOperand),
        };

        var (parent, state) = GameBuilder.BuildCopy(live.Players, live.Services.Stack);
        var (child, nested) = GameBuilder.BuildCopy(parent.Players, parent.Services.Stack);

        foreach (var (game, copy) in new[] { (parent, state), (child, nested) })
        {
            copy.IsComplete.Should().BeFalse();
            copy.OccurrenceIssues.Should().Equal(expected);
            game.Services.Triggers.Registered.OfType<DelayedTriggeredAbility>().Should().ContainSingle()
                .Which.Id.Should().Be(registered[1].Id);
        }
    }

    private static Permanent AttackWith(TestGame live, string name)
    {
        var source = (Permanent)live.Place(live.Alice, name);
        live.Script(live.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, live.Bob)]));
        return source;
    }

    private static Card Token(Player controller, string name) =>
        (Card)controller.Zones.Battlefield.GetCards().Single(c => c.Name == name);

    private static List<CardMovedEvent> ObserveExiles(IEventBus bus)
    {
        var moves = new List<CardMovedEvent>();
        bus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Exile) moves.Add(e);
        });
        return moves;
    }

    private static void CheckForks(TestGame live, DelayedTriggeredAbility original, ObjectRef sourceObject,
        Card token, bool supplied, Guid? entry, bool registered)
    {
        SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(13),
            _ => new ScriptedAgent { PlainAnswers = true }, supplied ? game.Services.Stack : null,
            game.Services.TurnState, game.Services.Cards);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        var sibling = Fork(live.Game);
        foreach (var copy in new[] { child, parent, sibling })
        {
            copy.State.IsComplete.Should().BeTrue();
            (copy.State.Stack is not null).Should().Be(supplied);
            copy.Game.Services.Stack.TopEntryId.Should().Be(entry);
            var carried = Assert.IsType<DelayedTriggeredAbility>(entry is null
                ? copy.Game.Services.Triggers.WaitingOrDelayed.Single() : copy.Game.Services.Stack.Top);
            carried.Should().NotBeSameAs(original);
            (carried.Id, carried.Timestamp, carried.ReplayTriggerSlot).Should()
                .Be((original.Id, original.Timestamp, original.ReplayTriggerSlot));
            Assert.IsType<TriggerProgram.EndOfCombatExileProgram>(carried.Program).Created.Should()
                .Be(Assert.IsType<TriggerProgram.EndOfCombatExileProgram>(original.Program).Created);
            carried.Source.Should().BeSameAs(copy.State.CardMap[((ICard)original.Source).InstanceId]);
            carried.CreationSource.Object.Should().Be(sourceObject);
            if (!registered) carried.SourceObject.Should().Be(sourceObject);
            carried.Controller.Should().BeSameAs(copy.Game.Players[0]);
            var local = (Card)copy.State.CardMap[token.InstanceId];
            carried.About.Named.Should().ContainSingle().Which.Current.Should().BeSameAs(local);
            local.Zone.Should().Be(ZoneType.Battlefield);
            var exiles = ObserveExiles(copy.Bus);
            Task.Run(async () =>
            {
                using var scope = copy.Driver.Open();
                copy.Driver.SetPosition(copy.Game.Players[0], live.Game.TurnNumber,
                    registered ? StepStateType.DeclareBlockers : StepStateType.EndOfCombat);
                if (registered) copy.Driver.BeginStep(StepStateType.EndOfCombat);
                await copy.Driver.PriorityRoundAsync();
                copy.Driver.BeginStep(StepStateType.BeginningOfCombat);
                copy.Driver.BeginStep(StepStateType.EndOfCombat);
                await copy.Driver.PriorityRoundAsync();
            }).GetAwaiter().GetResult();
            exiles.Should().ContainSingle().Which.Card.Should().BeSameAs(local);
            exiles[0].ObjectThatLeft.Should().Be(token.Ref);
            copy.Game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
        }
    }
}
