using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

public sealed class PhasingGroupsInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnAuraPhasesWithItsHostAndSurvivesStateBasedActions(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(host);
        var moves = game.Record<CardMovedEvent>();

        PhaseGroups.Apply([host], []);
        game.CheckStateBasedActions();

        Assert.True(aura.IsPhasedOut);
        Assert.Equal(host.Ref, aura.Phasing?.IndirectRoot);
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        PhaseGroups.Apply([], [host]);
        Assert.Same(host, aura.AttachedTo);
        Assert.Empty(moves);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnEquipmentChosenWithItsHostCannotReturnAlone(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        blade.AttachTo(host);

        PhaseGroups.Apply([blade, host], []);
        PhaseGroups.Apply([], [blade]);
        Assert.True(blade.IsPhasedOut);
        Assert.Equal(host.Ref, blade.Phasing?.IndirectRoot);
        PhaseGroups.Apply([], [host]);

        Assert.Same(host, blade.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NestedAttachmentsKeepTheirStateAndPhaseOutMatchesSeeTheWholeOldBoard(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        blade.AttachTo(host);
        // An Aura that legally enchants an Equipment without turning it into a creature.
        var aura = (Permanent)game.Place(game.Bob, "Steal Artifact");
        aura.AttachTo(blade);
        host.Tap();
        host.Counters.Add(CounterType.PlusOnePlusOne);
        host.MarkDamage(1);
        var timestamp = blade.Timestamp;
        var hostIdentity = host.Ref;
        var outEvents = game.Record<PermanentPhasedOutEvent>();
        var inEvents = game.Record<PermanentPhasedInEvent>();
        var moves = game.Record<CardMovedEvent>();
        var watcher = new TriggeredAbility(aura, game.Bob,
            new EventTriggerCondition<PermanentPhasedOutEvent>((e, _) =>
                e.Permanents.Contains(host) && e.Permanents.Contains(aura)
                && ReferenceEquals(aura.AttachedTo, blade) && ReferenceEquals(blade.AttachedTo, host)),
            effects: [Fx.Inline("gain 2", () => Fx.GainLife(game.Bob, 2))]);
        game.Services.Triggers.RegisterTriggeredAbility(watcher);

        PhaseGroups.Apply([aura, host], []);
        Assert.Equal(host.Ref, blade.Phasing?.IndirectRoot);
        Assert.Equal(host.Ref, aura.Phasing?.IndirectRoot);
        Assert.Equal(5, host.PhaseOutSnapshot?.Power);
        Assert.Equal(3, Assert.Single(outEvents).Permanents.Count);
        await game.ResolveAsync();
        Assert.Equal(22, game.Bob.LifeTotal);

        PhaseGroups.Apply([], [host, blade]);
        await game.ResolveAsync();
        Assert.Equal(3, Assert.Single(inEvents).Permanents.Count);
        Assert.Empty(moves);
        Assert.Equal(hostIdentity, host.Ref);
        Assert.Equal(timestamp, blade.Timestamp);
        Assert.Equal(1, host.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, host.MarkedDamage);
        Assert.True(host.IsTapped);
        Assert.Same(host, blade.AttachedTo);
        Assert.Same(blade, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnIncomingGroupAndAnOutgoingGroupShareOneTransition(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var returning = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var returningGear = (Permanent)game.Place(game.Alice, "Bonesplitter");
        returningGear.AttachTo(returning);
        var departing = (Permanent)game.Place(game.Bob, "Hill Giant");
        var departingGear = (Permanent)game.Place(game.Bob, "Bonesplitter");
        departingGear.AttachTo(departing);
        PhaseGroups.Apply([returning], []);

        var matched = new TriggeredAbility(departing, game.Bob,
            new EventTriggerCondition<PermanentPhasedOutEvent>((e, _) =>
                e.Objects.Contains(departing.Ref) && e.Objects.Contains(departingGear.Ref)
                && returning.IsPhasedOut && returningGear.IsPhasedOut
                && departing.IsPresentOnBattlefield && departingGear.IsPresentOnBattlefield),
            effects: [Fx.Inline("gain 2", () => Fx.GainLife(game.Bob, 2))]);
        game.Services.Triggers.RegisterTriggeredAbility(matched);
        game.Services.EventBus.Subscribe<PermanentPhasedInEvent>(e =>
        {
            Assert.Contains(returning.Ref, e.Objects);
            Assert.Same(returning, returningGear.AttachedTo);
            Assert.True(departing.IsPhasedOut);
            Assert.True(departingGear.IsPhasedOut);
        });

        PhaseGroups.Apply([departing], [returning]);
        await game.ResolveAsync();

        Assert.Equal(22, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnAuraThatPhasesInBeforeItsHostIsPutIntoTheGraveyard(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(host);

        PhaseGroups.Apply([aura], []);
        PhaseGroups.Apply([host], []);
        PhaseGroups.Apply([], [aura]);
        Assert.True(aura.IsPresentOnBattlefield);
        Assert.Null(aura.Enchanted);
        game.CheckStateBasedActions();

        // CR 702.26b,i, 704.5m. The host is treated as though it isn't on the battlefield.
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        PhaseGroups.Apply([], [host]);
        Assert.Empty(host.RetainedAttachments);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnEquipmentThatPhasesInBeforeItsHostStaysAndIsNotAttachedAgain(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        var aura = (Permanent)game.Place(game.Bob, "Steal Artifact");
        blade.AttachTo(host);
        aura.AttachTo(blade);

        PhaseGroups.Apply([blade], []);
        PhaseGroups.Apply([host], []);
        PhaseGroups.Apply([], [blade]);
        game.CheckStateBasedActions();

        Assert.True(blade.IsPresentOnBattlefield);
        Assert.Same(blade, aura.AttachedTo);
        PhaseGroups.Apply([], [host]);
        game.CheckStateBasedActions();

        // CR 702.26i, 704.5n. It phased in unattached, and nothing attaches it later.
        Assert.Null(blade.AttachedTo);
        Assert.Empty(host.Attachments);
        PhaseGroups.Apply([host], []);
        Assert.True(blade.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADirectlyPhasedAuraIsAttachedToAHostThatReturnsInTheSameEvent(bool auraFirst)
    {
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(host);
        PhaseGroups.Apply([aura], []);
        PhaseGroups.Apply([host], []);

        PhaseGroups.Apply([], auraFirst ? [aura, host] : [host, aura]);
        game.CheckStateBasedActions();

        Assert.Same(host, aura.AttachedTo);
    }

    [Fact]
    public async Task AnAttachmentWhoseHostLeavesTheGameWithItsOwnerStaysPhasedOut()
    {
        using var size = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        blade.AttachTo(host);
        PhaseGroups.Apply([host], []);

        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;
        PhaseGroups.Apply([], [host, blade]);
        game.CheckStateBasedActions();

        // CR 702.26g, k. It doesn't phase in by itself, and what it would come back with is gone.
        Assert.True(host.HasLeftTheGame);
        Assert.True(blade.IsPhasedOut);
        Assert.Equal(ZoneType.Battlefield, blade.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADirectlyPhasedEquipmentDoesNotReattachToABlinkedHost(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        blade.AttachTo(host);
        var original = host.Ref;

        PhaseGroups.Apply([blade], []);
        game.Leave(host, ZoneType.Exile);
        game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield);
        PhaseGroups.Apply([], [blade]);
        game.CheckStateBasedActions();

        Assert.NotEqual(original, host.Ref);
        Assert.Null(blade.AttachedTo);
        Assert.False(blade.IsAttachedToAnObjectThatIsGone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AGroupReturnsOnlyInTheForkThatPhasesItsRootIn(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        blade.AttachTo(host);
        PhaseGroups.Apply([host], []);

        var fork = SandboxGame.From(game.Players, new GameRandom(70),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkHost = Assert.IsAssignableFrom<Permanent>(fork.Game.TryGetRetained(host.Ref));
        var forkBlade = Assert.IsAssignableFrom<Permanent>(fork.Game.TryGetRetained(blade.Ref));
        Assert.Same(forkHost, forkBlade.RetainedAttachedTo);
        Assert.Equal(forkHost.Ref, forkBlade.Phasing?.IndirectRoot);
        PhaseGroups.Apply([], [forkHost]);

        Assert.Same(forkHost, forkBlade.AttachedTo);
        Assert.True(host.IsPhasedOut);
        Assert.True(blade.IsPhasedOut);
    }


    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AControlEffectCanExpireWhileTheGroupIsAway(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        blade.AttachTo(host);
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(host, game.Bob));
        var events = game.Record<CardMovedEvent>();
        Assert.Same(game.Bob, host.Controller);

        PhaseGroups.Apply([host], []);
        game.Services.Effects.ExpireEndOfTurn();

        Assert.Same(game.Alice, host.Controller);
        Assert.Equal(game.Bob.Id, host.Phasing?.ReturnControllerId);
        Assert.True(blade.IsPhasedOut);
        Assert.Empty(events);
        PhaseGroups.Apply([], [host]);
        Assert.Same(host, blade.AttachedTo);
        Assert.Same(game.Bob, blade.Controller);
    }

    [Fact]
    public async Task APhasedPermanentStillControlledByALeaverIsExiledWithoutALeavesTrigger()
    {
        using var size = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        host.ChangeController(game.Bob);
        var watcher = (Permanent)game.Place(game.Alice, "Syr Konrad, the Grim");
        var leaving = new TriggeredAbility(watcher, game.Alice,
            new EventTriggerCondition<CardMovedEvent>((e, _) => ReferenceEquals(e.Card, host) && e.LeavesBattlefield,
                timing: ZoneTriggerTiming.LookBack),
            effects: [Fx.Inline("gain 2", () => Fx.GainLife(game.Alice, 2))]);
        game.Services.Triggers.RegisterTriggeredAbility(leaving);

        PhaseGroups.Apply([host], []);
        var conceded = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await conceded;

        Assert.Equal(ZoneType.Exile, host.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(100, false)]
    [InlineData(10, true)]
    public void AttachmentClosureVisitsEachMemberOnceEvenWhenSelectedDirectly(int attachments, bool chain)
    {
        using var game = new TestGame(seed: 12);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attachedTo = host;
        for (var i = 0; i < attachments; i++)
        {
            var child = (Permanent)game.Place(game.Bob, chain ? "Faith's Fetters" : "Bonesplitter");
            child.AttachTo(attachedTo);
            if (chain) attachedTo = child;
        }
        var original = Fingerprint();
        var departures = game.Record<PermanentPhasedOutEvent>();
        var arrivals = game.Record<PermanentPhasedInEvent>();
        Permanent[] none = [];
        Permanent[] outgoing = [attachedTo, host, host];
        Permanent[] incoming = [host, attachedTo];
        PhaseGroups.Apply(none, none);
        var emptyBefore = GC.GetAllocatedBytesForCurrentThread();
        PhaseGroups.Apply(none, none);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - emptyBefore);
        Assert.Equal(original, Fingerprint());

        var before = GC.GetAllocatedBytesForCurrentThread();
        PhaseGroups.Apply(outgoing, none);
        PhaseGroups.Apply(none, incoming);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var left = Assert.Single(departures).Permanents;
        var returned = Assert.Single(arrivals).Permanents;

        Assert.Equal(attachments + 1, left.Count);
        Assert.Equal(left.Count, left.Distinct().Count());
        Assert.Equal(left, returned);
        Assert.Equal(original, Fingerprint());
        output.WriteLine($"attachments={attachments} chain={chain} members={left.Count} round-trip bytes={allocated}");

        string Fingerprint() =>
            StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    [Fact]
    public void ADirectlyPhasedAuraReturnsAttachedToAPlayerStillInTheGame()
    {
        using var game = new TestGame();
        var curse = (Permanent)game.Place(game.Alice, "Curse of Opulence");
        curse.AttachAura(game.Bob);

        PhaseGroups.Apply([curse], []);
        Assert.Null(curse.Enchanted);
        PhaseGroups.Apply([], [curse]);

        game.CheckStateBasedActions();
        Assert.Same(game.Bob, curse.Enchanted);
    }

    [Fact]
    public void AClosedCycleOfAttachmentsHasNoDirectRoot()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Faith's Fetters");
        var second = (Permanent)game.Place(game.Bob, "Faith's Fetters");
        first.AttachTo(second);
        second.AttachTo(first);
        var phasedOut = game.Record<PermanentPhasedOutEvent>();

        PhaseGroups.Apply([first], []);
        Assert.Equal(2, Assert.Single(phasedOut).Permanents.Count);
        Assert.True(first.Phasing?.IndirectRoot.HasValue);
        Assert.True(second.Phasing?.IndirectRoot.HasValue);

        PhaseGroups.Apply([], [first, second]);
        Assert.True(first.IsPhasedOut);
        Assert.True(second.IsPhasedOut);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhasedBanishingLightReturnsTheHeldCardSilentlyWhenItsOwnerLeaves(bool withVisibleSource)
    {
        using var size = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Bob).QueueTargets([host]);
        var exile = (Permanent)game.Enter(game.Bob, "Banishing Light");
        PhaseGroups.Apply([exile], []);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, host.Zone);

        Permanent? other = null;
        if (withVisibleSource)
        {
            other = (Permanent)game.Place(game.Alice, "Hill Giant");
            game.Script(game.Bob).QueueTargets([other]);
            game.Enter(game.Bob, "Banishing Light");
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, other.Zone);
        }
        var moves = game.Record<CardMovedEvent>();

        var conceded = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await conceded;

        Assert.True(exile.HasLeftTheGame);
        Assert.True(host.IsPresentOnBattlefield);
        Assert.DoesNotContain(moves, move => ReferenceEquals(move.Card, exile));
        if (other is not null)
        {
            Assert.True(other.IsPresentOnBattlefield);
            var first = Assert.Single(moves, move => ReferenceEquals(move.Card, host));
            var second = Assert.Single(moves, move => ReferenceEquals(move.Card, other));
            Assert.NotNull(first.Simultaneous);
            Assert.Same(first.Simultaneous, second.Simultaneous);
        }
    }

    [Fact]
    public async Task APhasedSourceExiledWhenControlWouldRevertToALeaverReleasesItsHold()
    {
        using var size = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Bob).QueueTargets([target]);
        var light = (Permanent)game.Game.CreateCard(game.Carol, "Banishing Light");
        game.Enter(game.Bob, light);
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(light, game.Alice));
        PhaseGroups.Apply([light], []);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, target.Zone);

        var conceded = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await conceded;
        Assert.Same(game.Alice, light.Controller);
        Assert.True(light.IsPhasedOut);

        game.Services.Effects.ExpireEndOfTurn();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, light.Zone);
        Assert.True(target.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task AnAttachmentStaysPhasedOutWhenTheMiddleOfItsChainLeavesTheGame()
    {
        using var size = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blade = (Permanent)game.Place(game.Bob, "Bonesplitter");
        var aura = (Permanent)game.Place(game.Carol, "Faith's Fetters");
        blade.AttachTo(host);
        aura.AttachTo(blade);
        PhaseGroups.Apply([host], []);

        var conceded = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await conceded;

        Assert.True(blade.HasLeftTheGame);
        Assert.True(aura.IsPhasedOut);
        PhaseGroups.Apply([], [host]);
        game.CheckStateBasedActions();

        // CR 702.26g. It comes back along with what it is attached to, and the Equipment is gone.
        Assert.True(host.IsPresentOnBattlefield);
        Assert.True(aura.IsPhasedOut);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AControlEffectEndingWhileAwayKeepsThePendingAttackAbilitysDefender(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var spitter = (Permanent)game.Place(game.Bob, "Scorch Spitter");
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(spitter, game.Alice));
        spitter.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(spitter, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            PhaseGroups.Apply([spitter], []);
            game.Services.Effects.ExpireEndOfTurn();
            Assert.Same(game.Bob, spitter.Controller);
            Assert.False(spitter.IsAttacking());
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(19, game.Bob.LifeTotal);
    }
}
