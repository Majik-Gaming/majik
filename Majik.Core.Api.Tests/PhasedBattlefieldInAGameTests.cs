using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Proposals;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PhasedBattlefieldInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OnlyPresentPermanentsAreInTheOrdinaryBattlefieldView(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Forest");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var token = (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var last = (Permanent)game.Place(game.Alice, "Island");
        game.Place(game.Bob, "Soul Warden");
        game.Place(game.Bob, "Blood Artist");
        var battlefield = game.Alice.Zones.Battlefield;
        var originalView = battlefield.CardsView;
        Assert.Equal(new ICard[] { first, bear, token, last }, originalView);
        Assert.Same(originalView, battlefield.CardsView);

        bear.Tap();
        bear.MarkDamage(1);
        bear.Counters.Add(CounterType.PlusOnePlusOne);
        var identity = bear.Ref;
        var tokenIdentity = token.Ref;
        var stamp = bear.Timestamp;
        bear.DefaultChosenColor = Majik.Core.ValueObjects.ManaColor.Green;
        var moves = game.Record<CardMovedEvent>();
        var triggers = game.Services.Triggers.PendingCount;
        var replacementChecks = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (_, _) => { replacementChecks++; return false; }, (move, _) => move));

        bear.SetPhasedStatus(new(game.Alice.Id));
        token.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(game.CheckStateBasedActions());

        Assert.Equal(2, battlefield.Count);
        Assert.Equal(new ICard[] { first, last }, battlefield.CardsView);
        Assert.Same(last, battlefield.CardsView[1]);
        Assert.Equal(battlefield.CardsView, battlefield.GetCards());
        Assert.False(battlefield.ContainsCard(bear));
        Assert.False(battlefield.ContainsCard(token));
        Assert.Same(originalView, battlefield.RetainedCardsView);
        Assert.Same(bear, battlefield.RetainedCardsView[1]);
        Assert.Same(token, battlefield.RetainedCardsView[2]);
        Assert.Null(game.Game.TryGet(identity));
        Assert.Null(game.Game.TryGet(tokenIdentity));
        Assert.Null(game.Game.LastKnown(identity));
        Assert.Equal(ZoneType.Battlefield, token.Zone);
        Assert.True(token.IsToken);
        Assert.Equal(identity, bear.Ref);
        Assert.Equal(stamp, bear.Timestamp);
        Assert.Same(game.Alice, bear.Controller);
        Assert.True(bear.IsTapped);
        Assert.Equal(Majik.Core.ValueObjects.ManaColor.Green, bear.DefaultChosenColor);
        Assert.Equal(1, bear.MarkedDamage);
        Assert.Equal(1, bear.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(moves);
        Assert.Equal(triggers, game.Services.Triggers.PendingCount);

        bear.SetPhasedStatus(null);
        token.SetPhasedStatus(null);
        Assert.Equal(new ICard[] { first, bear, token, last }, battlefield.CardsView);
        Assert.Same(originalView, battlefield.CardsView);
        Assert.Same(bear, game.Game.TryGet(identity));
        Assert.Same(token, game.Game.TryGet(tokenIdentity));
        Assert.Equal(0, replacementChecks);
        Assert.Empty(moves);
        Assert.Equal(triggers, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ForkRelinksTheRetainedGraphAndKeepsThePhaseOutController(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Bob, "Bonesplitter");
        gear.AttachTo(host);
        host.ChangeController(game.Bob);
        host.Counters.Add(CounterType.PlusOnePlusOne);
        host.LiveState.OrdinaryGoaders = 1;
        host.SetPhasedStatus(new(game.Bob.Id));
        gear.SetPhasedStatus(new(game.Bob.Id, host.Ref));

        var fork = SandboxGame.From(game.Players, new GameRandom(70),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var copiedHost = Assert.IsAssignableFrom<Permanent>(fork.Game.TryGetRetained(host.Ref));
        var copiedGear = Assert.IsAssignableFrom<Permanent>(fork.Game.TryGetRetained(gear.Ref));
        var copiedBob = fork.State.PlayerFor(game.Bob);
        Assert.NotSame(host, copiedHost);
        Assert.NotSame(gear, copiedGear);
        Assert.Equal(new PhasedStatus(copiedBob.Id), copiedHost.Phasing);
        Assert.Equal(new PhasedStatus(copiedBob.Id, copiedHost.Ref), copiedGear.Phasing);
        Assert.Same(copiedBob, copiedHost.Controller);
        Assert.Same(fork.Game.Services.Effects, copiedHost.ActiveEffects);
        Assert.Null(copiedGear.AttachedTo);
        Assert.Empty(copiedHost.Attachments);
        Assert.Same(copiedHost, copiedGear.RetainedAttachedTo);
        Assert.Same(copiedGear, Assert.Single(copiedHost.RetainedAttachments));
        Assert.Equal(1, copiedHost.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(copiedBob.Zones.Battlefield.CardsView);
        Assert.Null(fork.Game.TryGet(host.Ref));
        var snapshot = Assert.IsType<ObjectSnapshot>(fork.Game.CurrentOrLastKnown(host.Ref));
        Assert.NotSame(game.Game.CurrentOrLastKnown(host.Ref), snapshot);
        Assert.Same(copiedBob, snapshot.Controller);
        Assert.Same(copiedGear, Assert.Single(snapshot.Status.Attachments));

        copiedHost.LiveState.OrdinaryGoaders = 2;
        Assert.Equal(host.Phasing, copiedHost.Phasing);
        copiedHost.SetPhasedStatus(null);
        Assert.Equal(2u, copiedHost.LiveState.OrdinaryGoaders);
        Assert.Equal(1u, host.LiveState.OrdinaryGoaders);
        copiedGear.SetPhasedStatus(null);
        Assert.Same(copiedHost, fork.Game.TryGet(host.Ref));
        Assert.Same(copiedGear, fork.Game.TryGet(gear.Ref));
        Assert.True(host.IsPhasedOut);
        Assert.True(gear.IsPhasedOut);
        Assert.Null(gear.AttachedTo);
        Assert.Same(host, gear.RetainedAttachedTo);
    }

    [Fact]
    public void RetainedObjectsSurviveCostReversalAndLinkedExilePruning()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var sacrificed = game.Place(game.Alice, "Hill Giant");
        var exiled = game.Place(game.Bob, "Forest", ZoneType.Exile);
        source.RecordExiledBy(source.Ref, exiled);
        source.SetPhasedStatus(new(game.Alice.Id));
        var identity = source.Ref;

        var cost = TotalCost.Of([AdditionalCost.PayLife(2)], game.Alice, ManaSpendContext.None);
        var saved = Assert.IsType<PaidCosts>(PaidCosts.Remember(cost, PaymentPlan.Empty, new(game.Alice)));
        game.Services.Zones.MoveCard(sacrificed, ZoneType.Battlefield, ZoneType.Graveyard);
        saved.Undo();
        game.Game.ForgetUnreferencedObjects();

        Assert.Equal(new[] { sacrificed }, game.Alice.Zones.Battlefield.CardsView);
        Assert.Same(source, game.Game.TryGetRetained(identity));
        Assert.Equal(new PhasedStatus(game.Alice.Id), source.Phasing);
        Assert.Same(exiled, Assert.Single(game.Game.ExiledWith(identity)));
    }

    // Every ordinary read answers from the same set, whatever happened to the list.
    private static void ReadsAgree(TestGame game)
    {
        foreach (var player in game.Players)
        {
            var battlefield = player.Zones.Battlefield;
            var present = battlefield.RetainedCardsView.Where(c => c is not Permanent { IsPhasedOut: true }).ToArray();
            Assert.Equal(present.Length, battlefield.Count);
            Assert.Equal(present, battlefield.CardsView);
            Assert.Equal(present, battlefield.GetCards());
            Assert.All(battlefield.RetainedCardsView, c => Assert.Equal(present.Contains(c), battlefield.ContainsCard(c)));
        }
    }

    // CR 400.7, 702.26n, 800.4a. Rules can move an object that is phased out. The move ends the
    // object and its status before the list lets the card go, and the new object is phased in.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Library)]
    public void AMoveOfAPhasedPermanentLeavesTheOtherReadsRight(ZoneType destination)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        var moved = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var stays = (Permanent)game.Place(game.Alice, "Hill Giant");
        var token = (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        foreach (var permanent in new[] { moved, stays, token }) permanent.SetPhasedStatus(new(game.Alice.Id));
        ReadsAgree(game);

        game.Services.Zones.MoveCard(moved, ZoneType.Battlefield, destination);
        ReadsAgree(game);
        game.Services.Zones.MoveCard(token, ZoneType.Battlefield, destination);
        ReadsAgree(game);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView);

        game.Services.Zones.MoveCard(moved, destination, ZoneType.Battlefield);
        Assert.False(moved.IsPhasedOut);
        ReadsAgree(game);
        stays.SetPhasedStatus(null);
        ReadsAgree(game);
        Assert.Same(game.Alice.Zones.Battlefield.RetainedCardsView, game.Alice.Zones.Battlefield.CardsView);
    }

    [Fact]
    public void AControlChangeKeepsTheStatusOnBothLists()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Island");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bear.SetPhasedStatus(new(game.Alice.Id));
        ReadsAgree(game);

        bear.ChangeController(game.Bob);
        ReadsAgree(game);
        Assert.Contains(bear, game.Bob.Zones.Battlefield.RetainedCardsView);
        Assert.Equal(new PhasedStatus(game.Alice.Id), bear.Phasing);
        bear.SetPhasedStatus(null);
        ReadsAgree(game);
    }

    // CR 734.1. The status itself is what is taken back, with the place in the list.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReversedPaymentTakesTheStatusBack(bool phasedBefore)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        PhasedStatus? status = phasedBefore ? new(game.Alice.Id) : null;
        bear.SetPhasedStatus(status);
        var before = StateFingerprint.Of(game.Players, null, 0);
        ReadsAgree(game);
        var saved = Assert.IsType<PaidCosts>(PaidCosts.Remember(
            TotalCost.Of([AdditionalCost.PayLife(2)], game.Alice, ManaSpendContext.None), PaymentPlan.Empty, new(game.Alice)));

        bear.SetPhasedStatus(phasedBefore ? null : new(game.Bob.Id));
        giant.SetPhasedStatus(new(game.Alice.Id));
        ReadsAgree(game);
        Assert.NotEqual(before, StateFingerprint.Of(game.Players, null, 0));
        game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Exile);
        ReadsAgree(game);
        saved.Undo();

        ReadsAgree(game);
        Assert.Equal(status, bear.Phasing);
        Assert.False(giant.IsPhasedOut);
        Assert.Equal(before, StateFingerprint.Of(game.Players, null, 0));
    }

    [Fact]
    public void DepartingOwnerTakesAPhasedPermanentFromItsControllersListSilently()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bear.ChangeController(game.Bob);
        var reference = bear.Ref;
        bear.SetPhasedStatus(new(game.Bob.Id));
        var moves = game.Record<CardMovedEvent>();

        game.Game.Leave(game.Alice, LeaveReason.Conceded);

        Assert.True(bear.HasLeftTheGame);
        Assert.DoesNotContain(bear, game.Bob.Zones.Battlefield.RetainedCardsView);
        Assert.Null(game.Game.TryGetRetained(reference));
        Assert.DoesNotContain(moves, e => ReferenceEquals(e.Card, bear));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CleanupClearsMarkedDamageFromARetainedPermanent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            bear.MarkDamage(1);
            PhaseGroups.Apply([bear], []);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(bear.IsPhasedOut);
        Assert.Equal(0, bear.MarkedDamage);
        Assert.Same(bear, game.Game.TryGetRetained(bear.Ref));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void IndexedReadsUseTheCachedViewAndMembershipChangesInvalidateIt(int hidden)
    {
        using var game = new TestGame();
        var visible = (Permanent)game.Place(game.Alice, "Forest");
        var battlefield = game.Alice.Zones.Battlefield;
        var retained = battlefield.RetainedCardsView;
        var phased = new Permanent[hidden];
        for (var index = 0; index < hidden; index++)
        {
            phased[index] = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            phased[index].SetPhasedStatus(new(game.Alice.Id));
        }

        var view = battlefield.CardsView;
        Assert.Same(view, battlefield.CardsView);
        Assert.Same(visible, Assert.Single(view));

        var arriving = game.Place(game.Alice, "Island");
        Assert.Equal(new ICard[] { visible, arriving }, battlefield.CardsView);
        Assert.Equal(hidden + 2, retained.Count);
        foreach (var permanent in phased) permanent.SetPhasedStatus(null);
        Assert.Same(retained, battlefield.CardsView);
        Assert.Equal(hidden + 2, battlefield.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeededReplayRecreatesTheSameRetentionAndVisibleBoard(int seats)
    {
        const int seed = 321;
        GameFacade Position()
        {
            var alice = new Seat(Battlefield: ["Grizzly Bears", "Bonesplitter", "Forest"]);
            var other = new Seat();
            var facade = (seats == 2 ? LiveTable.Create(alice, other) : LiveTable.Create(alice, other, other, other)).Facade;
            var cards = facade.Alice.Zones.Battlefield.CardsView.Cast<Permanent>().ToArray();
            var host = cards.Single(c => c.Name == "Grizzly Bears");
            var gear = cards.Single(c => c.Name == "Bonesplitter");
            gear.AttachTo(host);
            // Drive the fixture from the game history so replay executes it at
            // the same boundary. No card or command supplies phasing.
            facade.EventBus.Subscribe<PhaseStateChangedEvent>(e =>
            {
                if (e.CurrentState != PhaseStateType.PreCombatMain || host.IsPhasedOut) return;
                PhaseGroups.Apply([host], []);
            });
            return facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var cancellation = new CancellationTokenSource();
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var root = live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == "Grizzly Bears");
        var gear = live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == "Bonesplitter");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed), ct: cancellation.Token);
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (root.IsPhasedOut && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            await live.SubmitAsync(SnapshotReplayTests.NextCommand(live, prompt) with { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);
        }

        using var copy = await GameFacade.FromSnapshot(live.SaveSnapshot(), Position, ct: cancellation.Token)
            .WaitAsync(HangGuard.Bound);
        var copiedRoot = Assert.IsAssignableFrom<Permanent>(copy.Game.TryGetRetained(root.Ref));
        var copiedGear = Assert.IsAssignableFrom<Permanent>(copy.Game.TryGetRetained(gear.Ref));
        Assert.Equal(root.Phasing, copiedRoot.Phasing);
        Assert.Equal(gear.Phasing, copiedGear.Phasing);
        Assert.Null(copiedGear.AttachedTo);
        Assert.Same(copiedRoot, copiedGear.RetainedAttachedTo);
        Assert.Null(copy.Game.TryGet(root.Ref));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(copy.Seats, copy.LiveStack, copy.Triggers.PendingCount));
        PhaseGroups.Apply([], [copiedRoot]);
        Assert.Same(copiedRoot, copiedGear.AttachedTo);
        Assert.True(root.IsPhasedOut);
        Assert.True(gear.IsPhasedOut);
        cancellation.Cancel();
    }
}
