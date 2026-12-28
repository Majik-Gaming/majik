using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PhasingViewsTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void APhasedPermanentIsTrackedOutsideTheLiveBattlefield(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Bob, "Bonesplitter");
        gear.AttachTo(host);
        PhaseGroups.Apply(phaseOut: [host], phaseIn: []);

        var snapshot = StateSnapshotter.Snapshot(Guid.NewGuid(), 1, StepStateType.PreCombatMain,
            game.Alice, game.Players, game.Services.Stack, viewer: game.Bob);
        Assert.All(snapshot.Players, p => Assert.Empty(p.Battlefield.Cards));
        var alice = JsonSerializer.SerializeToElement(snapshot.Players[0]);
        Assert.True(alice.TryGetProperty("PhasedOut", out var away));
        var entry = Assert.Single(away.EnumerateArray());
        Assert.Equal(host.InstanceId, entry.GetProperty("Id").GetGuid());
        Assert.Equal(game.Alice.Id, entry.GetProperty("ReturnSeatId").GetGuid());
        var bob = JsonSerializer.SerializeToElement(snapshot.Players[1]);
        Assert.Equal(host.InstanceId,
            Assert.Single(bob.GetProperty("PhasedOut").EnumerateArray()).GetProperty("RootId").GetGuid());

        var root = Assert.Single(snapshot.Players[0].PhasedOut!);
        Assert.Equal(host.Name, root.CardName);
        Assert.False(root.IsIndirect);
        var child = Assert.Single(snapshot.Players[1].PhasedOut!);
        Assert.True(child.IsIndirect);
        Assert.Equal(game.Alice.Id, child.ReturnSeatId);
    }

    [Fact]
    public void BothPhasingEventsAndTheAttachmentUseTheViewersFaceDownId()
    {
        using var facade = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Battlefield: ["Bonesplitter"])).Facade;
        var host = Assert.IsAssignableFrom<Permanent>(Assert.Single(facade.Alice.Zones.Battlefield.CardsView));
        var gear = Assert.IsAssignableFrom<Permanent>(Assert.Single(facade.Bob.Zones.Battlefield.CardsView));
        host.MarkFaceDown();
        gear.AttachTo(host);
        var alias = Assert.IsType<Guid>(host.FaceDownId);
        var events = new List<EventEnvelope>();
        using var sub = facade.SubscribeEnvelopes(events.Add);

        PhaseGroups.Apply([host], []);

        var other = facade.GetStateFor(facade.Bob.Id)!;
        var hidden = Assert.Single(other.Players[0].PhasedOut!);
        Assert.Equal(alias, hidden.Id);
        Assert.Equal(StateSnapshotter.FaceDownName, hidden.CardName);
        Assert.True(hidden.IsFaceDown);
        Assert.Equal(alias, Assert.Single(other.Players[1].PhasedOut!).RootId);
        var own = Assert.Single(facade.GetStateFor(facade.Alice.Id)!.Players[0].PhasedOut!);
        Assert.Equal(host.InstanceId, own.Id);
        Assert.Equal("Grizzly Bears", own.CardName);

        PhaseGroups.Apply([], [host]);

        Assert.Collection(events,
            e => Check(e, nameof(PermanentPhasedOutEvent)),
            e => Check(e, nameof(PermanentPhasedInEvent)));
        Assert.All(facade.GetStateFor(facade.Bob.Id)!.Players, player =>
            Assert.False(JsonSerializer.SerializeToElement(player).TryGetProperty("PhasedOut", out _)));
        Assert.Equal(alias, Assert.Single(facade.GetStateFor(facade.Bob.Id)!.Players[0].Battlefield.Cards).InstanceId);

        void Check(EventEnvelope e, string type)
        {
            Assert.Equal(type, e.Public.Type);
            Assert.Equal(new[] { alias, gear.InstanceId }, e.PerPlayer![facade.Bob.Id].Payload
                .GetProperty("permanentIds").EnumerateArray().Select(id => id.GetGuid()));
            Assert.Equal(new[] { alias, gear.InstanceId }, e.Spectator!.Payload
                .GetProperty("permanentIds").EnumerateArray().Select(id => id.GetGuid()));
        }
    }

    [Theory]
    [InlineData("print")]
    [InlineData("copy")]
    [InlineData("clone")]
    [InlineData("token")]
    [InlineData("face-down token")]
    [InlineData("back face")]
    public async Task AnAbsentObjectKeepsTheNameTheTableKnewItBy(string kind)
    {
        using var game = new TestGame();
        var donor = (Permanent)game.Place(game.Bob, "Hill Giant");
        Permanent card;
        switch (kind)
        {
            case "clone":
                game.Script(game.Alice).QueueFromPile(donor);
                card = (Permanent)await game.EnterAsync(game.Alice, "Clone");
                break;
            case "token" or "face-down token":
                card = TokenFactory.CreateCopies(donor, game.Alice).Single();
                if (kind == "face-down token") card.MarkFaceDown();
                break;
            case "back face":
                card = (Permanent)game.Place(game.Alice, "Delver of Secrets");
                card.MdfcState!.Turn();
                card.SyncFaceRegistrations();
                break;
            default:
                card = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                if (kind == "copy") CopyEffects.RegisterCopy(game.Services.Effects, card, donor, expiresAtEndOfTurn: false);
                break;
        }
        var shown = Assert.Single(Snapshot(game).Players[0].Battlefield.Cards);

        PhaseGroups.Apply([card], []);

        var away = Assert.Single(Snapshot(game).Players[0].PhasedOut!);
        Assert.Equal((shown.InstanceId, shown.Name, shown.IsToken, shown.IsFaceDown), (away.Id, away.CardName, away.IsToken, away.IsFaceDown));
        var (copy, _) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.Equal(away.CardName, Assert.Single(StateSnapshotter.Snapshot(Guid.NewGuid(), 1, StepStateType.PreCombatMain,
            copy.Players[0], copy.Players, copy.Services.Stack, viewer: copy.Players[1]).Players[0].PhasedOut!).CardName);

        static GameStateDto Snapshot(TestGame game) => StateSnapshotter.Snapshot(Guid.NewGuid(), 1, StepStateType.PreCombatMain,
            game.Alice, game.Players, game.Services.Stack, viewer: game.Bob);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AFaceDownPhasedPermanentIsRevealedWhenItsOwnerConcedes(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Alice, "Willbender");
        host.MarkFaceDown();
        host.ChangeController(game.Bob);
        PhaseGroups.Apply([host], []);
        var alias = Assert.IsType<Guid>(host.FaceDownId);
        var reveals = game.Record<CardRevealedEvent>();
        var moves = game.Record<CardMovedEvent>();

        game.Game.Leave([game.Alice], LeaveReason.Conceded);

        var reveal = Assert.Single(reveals);
        var payload = EventPayloadBuilder.Build(reveal, game.Game.Spectator, null, game.Services.Stack);
        Assert.Equal("Willbender", payload.GetProperty("cardName").GetString());
        Assert.Equal(alias, payload.GetProperty("cardId").GetGuid());
        Assert.Equal(host.InstanceId, payload.GetProperty("revealedCardId").GetGuid());
        Assert.Empty(moves);
        Assert.Equal(seats > 2, host.HasLeftTheGame);
    }

    [Fact]
    public async Task ATargetThatPhasedOutAfterTheOfferIsRefusedAsStale()
    {
        using var game = new TestGame();
        var away = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var present = (Permanent)game.Place(game.Bob, "Hill Giant");
        var agent = new RemoteAgent(game.Alice);
        var context = new GameContext(game.Alice, game.Players, game.Alice, 1,
            StepStateType.PreCombatMain, game.Services.Stack);
        var choice = agent.ChooseTargetsAsync(context, new TargetRequest("choose a creature", 1, 1, [away, present]));
        Assert.Contains(agent.PendingPayload!.Candidates!, card => card.InstanceId == away.InstanceId);
        PhaseGroups.Apply([away], []);

        Assert.Throws<InvalidOperationException>(() => agent.Submit(
            new ChooseTargetsCommand([away.InstanceId]) { PlayerId = game.Alice.Id }));
        Assert.False(choice.IsCompleted);
        agent.Submit(new ChooseTargetsCommand([present.InstanceId]) { PlayerId = game.Alice.Id });
        Assert.Same(present, Assert.Single(await choice.WaitAsync(HangGuard.Bound)));
    }

    [Fact]
    public void APhasedCommanderIsStillTheOwnersCommander()
    {
        const string name = "Isamaru, Hound of Konda";
        using var facade = LiveTable.CreateCommander(new Seat(), name, new Seat(), name).Facade;
        var commander = Assert.IsAssignableFrom<Permanent>(Assert.Single(facade.Game.CommanderCardsOf(facade.Alice)));
        facade.Game.Place(facade.Bob, commander, ZoneType.Battlefield);
        var source = Assert.IsAssignableFrom<Permanent>(facade.Game.CreateCard(facade.Alice, "Grizzly Bears"));
        facade.Game.Place(facade.Alice, source, ZoneType.Battlefield);
        Assert.Equal(1, Quantity.YourGreatestCommanderManaValue.In(source));
        PhaseGroups.Apply([commander], []);

        Assert.Same(commander, Assert.Single(facade.Game.CommanderCardsOf(facade.Alice)));
        Assert.Empty(facade.Bob.Zones.Battlefield.CardsView);
        Assert.Equal(0, Quantity.YourGreatestCommanderManaValue.In(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayRestoresThePhasedSnapshotAndTheSamePriorityOffer(int seats)
    {
        const int seed = 91;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var cancellation = new CancellationTokenSource();
        using var original = Position();
        var land = Assert.IsAssignableFrom<Permanent>(Assert.Single(original.Alice.Zones.Battlefield.CardsView));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        GameStateDto? observed = null;
        using var events = original.Subscribe(e =>
        {
            if (e.Type == nameof(PermanentPhasedOutEvent)) observed = original.GetStateFor(original.Bob.Id);
        });
        await original.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: seats + 1, rng: new GameRandom(seed), ct: cancellation.Token);
        // A view that somebody reads is the one an event refreshes.
        Assert.Empty(original.GetStateFor(original.Bob.Id)!.Players[0].PhasedOut ?? []);

        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (land.IsPhasedOut && prompt.PlayerId == original.Alice.Id
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
                Assert.Equal("Forest", save.InstanceNames![land.InstanceId]);
                var saved = Assert.Single(save.State.Players[0].PhasedOut!);
                Assert.Equal(land.InstanceId, saved.Id);
                Assert.Equal(saved, Assert.Single(Assert.IsType<GameStateDto>(observed).Players[0].PhasedOut!));
                Assert.Equal(1, original.Services.Registries.UntapSteps.StepSkips![original.Alice.Id]);
                var replayPrompts = Channel.CreateUnbounded<PromptDto>();
                using var replay = await GameFacade.FromSnapshot(save, Position,
                    f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), ct: cancellation.Token)
                    .WaitAsync(HangGuard.Bound);
                var actual = Assert.Single(replay.GetState().Players[0].PhasedOut!);
                Assert.Equal(saved, actual);
                Assert.Equal(1, replay.Services.Registries.UntapSteps.StepSkips![replay.Alice.Id]);
                PromptDto? offer = null;
                while (replayPrompts.Reader.TryRead(out var next)) offer = next;
                Assert.NotNull(offer);
                Assert.Equal(prompt.ExpectedKinds, offer.ExpectedKinds);
                Assert.Equal(prompt.PlayerId, offer.PlayerId);
                Assert.Equal(JsonSerializer.Serialize(prompt.LegalActions), JsonSerializer.Serialize(offer.LegalActions));
                Assert.DoesNotContain(offer.LegalActions!.ActivatableAbilities, a => a.PermanentInstanceId == saved.Id);
                Assert.Empty(replay.GetState().Players[0].Battlefield.Cards);
                break;
            }
            await original.SubmitAsync(SnapshotReplayTests.NextCommand(original, prompt) with { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);
        }
        await cancellation.CancelAsync();

        GameFacade Position()
        {
            var alice = new Seat(Battlefield: ["Forest"]);
            var other = new Seat();
            var facade = (seats == 2 ? LiveTable.Create(alice, other) : LiveTable.Create(alice, other, other, other)).Facade;
            var forest = (Permanent)Assert.Single(facade.Alice.Zones.Battlefield.CardsView);
            facade.EventBus.Subscribe<TurnStartedEvent>(e =>
            {
                if (e.TurnNumber != 1) return;
                PhaseGroups.Apply([forest], []);
                UntapStepRestrictions.SkipNextStep(facade.Alice);
            });
            return facade;
        }
    }

    [Fact]
    public void FingerprintsDistinguishIdenticalRootsAndCopiesRenameThePhaseIds()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Bob, "Bonesplitter");
        gear.AttachTo(first);
        PhaseGroups.Apply([first, second], []);
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, 0);
        var (copy, state) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.Equal(fingerprint, StateFingerprint.Of(state.Players, copy.Services.Stack, 0));

        gear.SetPhasedStatus(new(game.Alice.Id, second.Ref));
        Assert.NotEqual(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, 0));
        gear.SetPhasedStatus(new(game.Bob.Id, first.Ref));
        Assert.NotEqual(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, 0));

        var copyOfGear = Assert.IsAssignableFrom<Permanent>(state.CopyOf(gear));
        var copyOfRoot = Assert.IsAssignableFrom<Permanent>(state.CopyOf(first));
        var renamed = SeatCanonicalForm.Apply(copy);
        Assert.Equal(renamed[first.Ref.CardId], copyOfRoot.Ref.CardId);
        Assert.Equal(new PhasedStatus(renamed[game.Alice.Id], copyOfRoot.Ref), copyOfGear.Phasing);
        PhaseGroups.Apply([], [copyOfRoot]);
        Assert.Same(copyOfRoot, copyOfGear.AttachedTo);
        Assert.True(gear.IsPhasedOut);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FingerprintsAndCanonicalCopiesDistinguishPendingUntapState(bool skip)
    {
        using var game = new TestGame(carol: new());
        var seat = skip ? game.Alice : game.Bob;
        if (!skip) seat.HasLost = true;
        var card = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        card.SetPhasedStatus(new(seat.Id));
        var before = Copy();
        using (game.Game.EnterScope())
        {
            if (skip) UntapStepRestrictions.SkipNextStep(seat);
            else UntapStepRestrictions.DepartedTurnPassed(seat);
        }
        var first = Copy();
        var second = Copy();

        Assert.NotEqual(Fingerprint(before), Fingerprint(first));
        Assert.Equal(Fingerprint(game.Game), Fingerprint(first));

        SeatCanonicalForm.Apply(before);
        var names = SeatCanonicalForm.Apply(first);
        SeatCanonicalForm.Apply(second);
        var firstStore = first.Services.Registries.UntapSteps;
        Assert.NotEqual(Fingerprint(before), Fingerprint(first));
        Assert.Equal(Fingerprint(first), Fingerprint(second));
        if (skip) Assert.Equal(new KeyValuePair<Guid, int>(names[seat.Id], 1), Assert.Single(firstStore.StepSkips!));
        else Assert.Equal(names[seat.Id], Assert.Single(firstStore.DepartedReturnSeats!));

        Majik.Core.Game.Game Copy() => GameBuilder.BuildCopy(game.Players, game.Services.Stack,
            game.Services.TurnState, game.Services.Cards).Game;
        static string Fingerprint(Majik.Core.Game.Game copy) =>
            StateFingerprint.Of(copy.Players, copy.Services.Stack, copy.Services.Triggers.PendingCount);
    }
}
