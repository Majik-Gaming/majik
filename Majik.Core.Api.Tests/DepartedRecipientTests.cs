using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class DepartedRecipientTests
{
    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private static PlayerDto Seat(GameStateDto state, Player player) => state.Players.Single(p => p.Id == player.Id);

    private static void AssertHiddenHand(GameStateDto state, Player owner) =>
        Seat(state, owner).Hand.Cards.Should().NotBeEmpty().And.OnlyContain(c =>
            c.Name == "(hidden)" && c.InstanceId == Guid.Empty && !c.IsRevealed);

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void SnapshotUsesTheSpectatorViewAcrossAllPrivateGrants(int seats)
    {
        using var table = new TestGame(carol: new(), dave: seats == 5 ? new() : null, erin: seats == 5 ? new() : null);
        var (owner, leaver, remaining) = (table.Alice, table.Bob, table.Carol);
        var hand = table.Place(owner, "Lightning Bolt", ZoneType.Hand);
        var library = table.Place(owner, "Forest", ZoneType.Library);
        var exile = table.Place(owner, "Grizzly Bears", ZoneType.Library);
        table.Services.Zones.ExileFaceDown(exile, ZoneType.Library, [leaver, remaining], owner);
        var permanent = (Permanent)table.Place(leaver, "Island");
        permanent.MarkFaceDown();
        var spellCard = (Permanent)table.Place(leaver, "Wind Drake", ZoneType.Hand);
        var spell = table.PushSpell(leaver, spellCard);
        spellCard.MarkFaceDown();
        using var handLook = HandReveals.ShowTo(leaver, [hand]);
        using var libraryLook = HiddenZoneReveals.Show([library], ZoneType.Library, [leaver, remaining]);
        var libraryShown = new CardRevealedEvent(library, owner, ZoneType.Library, "Look", [leaver, remaining]);
        var spectator = table.Game.Spectator!;

        GameStateDto Snapshot(Player? viewer) => StateSnapshotter.Snapshot(
            Guid.Empty, 1, null, owner, table.Players, table.Services.Stack, viewer);

        Seat(Snapshot(owner), owner).Hand.Cards.Single().IsRevealed.Should().BeTrue();
        SeatCardView.Of(leaver, library).MayKnowFace.Should().BeTrue();
        leaver.HasLost = true;
        var masked = Snapshot(leaver);
        Json(masked).Should().Be(Json(Snapshot(spectator) with { YouPlayerId = leaver.Id }));
        Seat(Snapshot(owner), owner).Hand.Cards.Single().IsRevealed.Should().BeFalse();
        AssertHiddenHand(masked, owner);

        foreach (var viewer in new[] { leaver, remaining, spectator })
        {
            var state = Snapshot(viewer);
            var handView = SeatCardView.Of(viewer, hand);
            Seat(state, owner).Hand.Cards.Single().InstanceId.Should().Be(handView.Key);
            var libView = SeatCardView.Of(viewer, library);
            libView.MayKnowFace.Should().Be(viewer == remaining);
            // The library look is offered by the decision, while the board carries only its count.
            Seat(state, owner).Library.Cards.Should().OnlyContain(c => c.InstanceId == Guid.Empty);
            EventPayloadBuilder.Build(libraryShown, viewer).GetProperty("cardId").GetGuid().Should().Be(libView.Key);
            AssertCard(Seat(state, owner).Exile.Cards.Single(), SeatCardView.Of(viewer, exile));
            AssertCard(Seat(state, leaver).Battlefield.Cards.Single(), SeatCardView.Of(viewer, permanent));
            AssertCard(state.Stack.Single().Card!, SeatCardView.Of(viewer, spell));
        }
        Seat(Snapshot(null), owner).Exile.Cards.Single().FaceDownCard!.Name.Should().Be(exile.Name);

        using (HandReveals.RevealToAll([hand]))
        {
            Seat(Snapshot(leaver), owner).Hand.Cards.Single().Name.Should().Be(hand.Name);
            Seat(Snapshot(spectator), owner).Hand.Cards.Single().Name.Should().Be(hand.Name);
        }
        AssertHiddenHand(Snapshot(leaver), owner);
        AssertHiddenHand(Snapshot(spectator), owner);
    }

    private static void AssertCard(CardSnapshotDto dto, SeatCardView view)
    {
        dto.InstanceId.Should().Be(view.Key);
        if (view.TryGetFace(out var face)) dto.FaceDownCard!.Name.Should().Be(face.Name);
        else dto.FaceDownCard.Should().BeNull();
    }

    [Fact]
    public void HistoricalLooksRemainRecordedWhileNewPayloadsRespectDeparture()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var (owner, leaver, looker) = (table.Seats[0], table.Seats[1], table.Seats[2]);
        using var scope = table.Game.EnterScope();
        var toHand = new Creature("Private card", "{1}", 1, 1);
        var toGraveyard = new Creature("Public card", "{1}", 1, 1);
        List<CardMovedEvent> moves = [];
        table.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        List<EventEnvelope> history = [];
        using var envelopes = table.SubscribeEnvelopes(history.Add);
        foreach (var card in new[] { toHand, toGraveyard })
        {
            card.SetOwner(owner);
            table.Place(owner, card, ZoneType.Library);
            table.Services.Zones.ExileFaceDown(card, ZoneType.Library, [leaver, looker], owner);
        }
        var frozen = moves.First(e => e.ToZone == ZoneType.Exile);
        var alias = toHand.FaceDownId;
        var earlier = history.Where(e => e.PerPlayer is not null).ToArray();
        var bytes = Json(earlier);
        Assert.Contains(toHand.Name, EventPayloadBuilder.Build(frozen, leaver).GetRawText());

        table.Game.Leave(leaver, LeaveReason.Conceded);

        var spectator = table.Game.Spectator!;
        EventPayloadBuilder.Build(frozen, leaver).GetRawText()
            .Should().Be(EventPayloadBuilder.Build(frozen, spectator).GetRawText());
        EventPayloadBuilder.Build(frozen, looker).GetRawText().Should().Contain(toHand.Name);
        table.Services.Zones.MoveCard(toHand, ZoneType.Exile, ZoneType.Hand);
        table.Services.Zones.MoveCard(toGraveyard, ZoneType.Exile, ZoneType.Graveyard);

        var hand = history.Last(e => e.Public.Type == nameof(CardMovedEvent)
            && e.Public.Payload.GetProperty("to").GetString() == "Hand");
        hand.PerPlayer![leaver.Id].Should().BeSameAs(hand.Spectator);
        hand.PerPlayer[leaver.Id].Payload.GetProperty("cardId").GetGuid().Should().Be(alias!.Value);
        hand.PerPlayer[leaver.Id].Payload.GetRawText().Should().NotContain(toHand.Name).And.NotContain(toHand.InstanceId.ToString());
        var graveyard = history.Last(e => e.Public.Type == nameof(CardMovedEvent));
        graveyard.PerPlayer![leaver.Id].Should().BeSameAs(graveyard.Spectator);
        graveyard.Spectator!.Payload.GetProperty("arrival").GetProperty("name").GetString().Should().Be(toGraveyard.Name);
        Json(earlier).Should().Be(bytes);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task ReadsAreMaskedFromTheLossNotificationThroughReconnect(int seats)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(seats));
        var (leaver, owner) = (table.Seats[0], table.Seats[1]);
        var startingCard = new Land(FacadeSeats.LandOf(1));
        startingCard.SetOwner(owner);
        table.Place(owner, startingCard, ZoneType.Hand);
        using var look = HandReveals.ShowTo(leaver, [startingCard]);
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
        Seat(table.GetStateFor(leaver.Id)!, owner).Hand.Cards.Should().Contain(c => c.InstanceId == startingCard.InstanceId);
        var atLoss = new TaskCompletionSource<GameStateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lost = table.Subscribe(e =>
        {
            if (e.Type == nameof(PlayerLostEvent))
                atLoss.TrySetResult(ReadFromWorker(table, leaver));
        });
        List<GameStateDto> later = [];
        var pendingPrompts = Channel.CreateUnbounded<PromptDto>();
        using var prompts = table.SubscribePrompts(p =>
        {
            if (!leaver.HasLost) return;
            later.Add(table.GetStateFor(leaver.Id)!);
            pendingPrompts.Writer.TryWrite(p);
        });
        await table.ConcedeAsync(leaver.Id).WaitAsync(HangGuard.Bound);
        var snapshot = await atLoss.Task.WaitAsync(HangGuard.Bound);
        Seat(snapshot, leaver).HasLost.Should().BeTrue();
        AssertHiddenHand(snapshot, owner);

        if (seats == 2)
        {
            Seat(snapshot, leaver).Hand.Cards.Should().NotBeEmpty().And.OnlyContain(c => c.Name == FacadeSeats.LandOf(0));
            return;
        }

        var read = await Task.Run(() => table.GetStateFor(leaver.Id)!);
        AssertHiddenHand(read, owner);
        List<EventEnvelope> reconnect = [];
        using var events = await Task.Run(() => table.SubscribeEnvelopes(reconnect.Add));
        table.EventBus.Subscribe<TurnStartedEvent>(turn =>
        {
            if (turn.TurnNumber == 1) Fx.DrawCardsForTests(owner, 1);
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            table.SubmitAsync(new PassPriorityCommand { PlayerId = leaver.Id }));
        var departed = table.Game.Departures.ToArray();
        await table.ConcedeAsync(leaver.Id).WaitAsync(HangGuard.Bound);
        table.Game.Departures.Should().Equal(departed);

        foreach (var seat in table.Seats.Skip(1))
        {
            var pending = await pendingPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            pending.PlayerId.Should().Be(seat.Id);
            pending.ExpectedKinds.Should().Contain(nameof(MulliganCommand));
            await table.SubmitAsync(new MulliganCommand(true) { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        for (var i = 0; i < 3; i++)
        {
            var pending = await pendingPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            pending.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
            await table.SubmitAsync(new PassPriorityCommand { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        later.Should().HaveCountGreaterThanOrEqualTo(4);
        foreach (var view in later) AssertHiddenHand(view, owner);
        var masked = reconnect.Where(e => e.PerPlayer is not null).ToArray();
        masked.Should().NotBeEmpty();
        foreach (var e in masked)
        {
            e.PerPlayer!.Keys.Should().BeEquivalentTo(table.Seats.Select(p => p.Id));
            e.PerPlayer[leaver.Id].Should().BeSameAs(e.Spectator);
        }
    }

    [Fact]
    public async Task EverySimultaneousLoserIsMaskedAtTheFirstNotification()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(5));
        var leavers = table.Seats.Take(2).ToArray();
        var owner = table.Seats[2];
        GameStateDto[]? first = null;
        using var lost = table.Subscribe(e =>
        {
            if (e.Type == nameof(PlayerLostEvent))
                first ??= leavers.Select(p => ReadFromWorker(table, p)).ToArray();
        });
        table.EventBus.Subscribe<PriorityReceivedEvent>(_ =>
        {
            if (first is not null) return;
            using var a = HandReveals.ShowTo(leavers[0], owner.Zones.Hand.GetCards());
            using var b = HandReveals.ShowTo(leavers[1], owner.Zones.Hand.GetCards());
            table.Game.Leave(leavers, LeaveReason.Lost);
        });
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
        foreach (var seat in table.Seats)
            await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);

        first.Should().NotBeNull();
        foreach (var state in first!)
        {
            leavers.Should().OnlyContain(p => Seat(state, p).HasLost);
            AssertHiddenHand(state, owner);
        }
    }

    // Facade subscribers run outside the engine flow, so the worker reads the
    // immutable published state even while publication is paused at this event.
    private static GameStateDto ReadFromWorker(GameFacade table, Player player) =>
        Task.Run(() => table.GetStateFor(player.Id)!).GetAwaiter().GetResult();

    // ConcedeAsync completes once the player has left. The remaining seats'
    // published views follow with the next prompt, so a test that reads one waits for it.
    private static async Task ConcedeUntilTheNextPromptAsync(GameFacade table, Player leaver)
    {
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var prompts = table.SubscribePrompts(_ =>
        {
            if (leaver.HasLost) next.TrySetResult();
        });
        await table.ConcedeAsync(leaver.Id).WaitAsync(HangGuard.Bound);
        await next.Task.WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task ConcessionDuringCliquesLookEndsPrivateDeliveryAndTheGameContinues(int seats)
    {
        const string commander = "Isamaru, Hound of Konda";
        using var game = WireTable.Commander([
            new WireSeat(commander, Hand: ["Vendilion Clique"], Battlefield: ["Island", "Island", "Island"]),
            new WireSeat(commander, Hand: ["Lightning Bolt"]),
            .. Enumerable.Repeat(new WireSeat(commander), seats - 2)]);
        var table = game.Facade;
        var (leaver, target) = (table.Seats[0], table.Seats[1]);
        var clique = leaver.Zones.Hand.GetCards().Single();
        game.PreferTargets.Add(target.Id);
        var cast = false;
        game.Act = (seat, _) =>
        {
            if (seat != 0 || cast || table.CurrentPhase != StepStateType.PreCombatMain) return null;
            cast = true;
            return new CastSpellCommand(clique.InstanceId, [], null, null);
        };
        Task? concession = null;
        GameStateDto? during = null;
        GameStateDto? after = null;
        List<(Guid Asked, GameStateDto View)> later = [];
        game.RevealAnswer = p => p.PlayerId == leaver.Id ? null : new ChooseFromRevealedCommand(null);
        static bool IsLook(PromptDto p) => p.ExpectedKinds.Contains(nameof(ChooseFromRevealedCommand));
        using var first = table.SubscribePrompts(p =>
        {
            if (concession is not null || p.PlayerId != leaver.Id || !IsLook(p)) return;
            during = table.GetStateFor(leaver.Id);
            concession = table.ConcedeAsync(leaver.Id);
        });
        using var second = table.SubscribePrompts(p =>
        {
            if (leaver.HasLost) later.Add((p.PlayerId, table.GetStateFor(leaver.Id)!));
        });
        using var events = table.Subscribe(e =>
        {
            if (e.Type == nameof(PlayerLostEvent)) after = ReadFromWorker(table, leaver);
        });

        await game.RunAsync(2);

        game.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        Seat(during!, target).Hand.Cards.Should().Contain(c => c.Name == "Lightning Bolt" && c.IsRevealed);
        AssertHiddenHand(after!, target);
        later.Should().NotBeEmpty().And.OnlyContain(p => p.Asked != leaver.Id);
        foreach (var (_, view) in later) AssertHiddenHand(view, target);
        game.Prompts.Should().Contain(p => p.PlayerId == target.Id);
        (await table.FullGameTask!).TurnsPlayed.Should().Be(2);
    }

    // CR 104.1, 104.3a, 704.3, 704.5j, 800.4a: the legend choice is asked while the
    // game goes on, also of the seat that loses. A concession is a separate event.
    [Theory]
    [InlineData(2, "terminal")]
    [InlineData(3, "terminal")]
    [InlineData(3, "owned")]
    [InlineData(3, "answered")]
    [InlineData(3, "conceded")]
    [InlineData(3, "disconnected")]
    [InlineData(4, "retry")]
    public async Task ALossInTheSamePassAsALegendChoiceDoesNotStallTheGame(int seats, string mode)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(seats));
        var (loser, owner) = (table.Seats[0], table.Seats[1]);
        var legendOwner = mode == "retry" ? table.Seats[2] : mode == "owned" ? loser : owner;
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));

        Creature PutLegend(Player controller, Player cardOwner, string name)
        {
            var legend = new Creature(name, "{1}", 1, 1);
            legend.SetPrintedSupertypes([CardSupertype.Legendary]);
            legend.SetOwner(cardOwner);
            table.Place(cardOwner, legend, ZoneType.Battlefield);
            if (controller != cardOwner) table.Services.Effects.Register(ControlEffects.Gain(legend, controller));
            return legend;
        }

        Creature[] legends = [];
        table.EventBus.Subscribe<PriorityReceivedEvent>(_ =>
        {
            if (legends.Length != 0) return;
            legends = [PutLegend(loser, legendOwner, "Twice-named"), PutLegend(loser, legendOwner, "Twice-named")];
            if (mode == "retry")
            {
                PutLegend(owner, owner, "Second conflict");
                PutLegend(owner, owner, "Second conflict");
            }
            Fx.LoseLife(loser, loser.LifeTotal);
            if (mode == "terminal" && seats == 3)
                Fx.LoseLife(table.Seats[2], table.Seats[2].LifeTotal);
        });

        var offered = new List<(Guid Seat, bool AlreadyLost)>();
        var deaths = new List<(CardMovedEvent Move, bool LoserFlagged)>();
        var atLoss = new TaskCompletionSource<GameStateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? concession = null;
        Creature? kept = null;
        table.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Graveyard && legends.Any(legend => ReferenceEquals(legend, e.Card)))
                deaths.Add((e, loser.HasLost));
        });
        using var lost = table.Subscribe(e =>
        {
            if (e.Type == nameof(PlayerLostEvent) && loser.HasLost)
                atLoss.TrySetResult(ReadFromWorker(table, loser));
        });
        using var prompts = table.SubscribePrompts(p =>
        {
            if (p.ExpectedKinds.Contains(nameof(ChoiceCommand)) && p.Candidates?.Count > 1)
            {
                offered.Add((p.PlayerId, loser.HasLost));
                if (mode == "conceded" && p.PlayerId == loser.Id)
                    concession = table.ConcedeAsync(loser.Id);
                else if (mode == "retry" && p.PlayerId == owner.Id)
                    concession = table.ConcedeAsync(owner.Id);
                else if (mode == "disconnected" && p.PlayerId == loser.Id)
                    table.RemoteAgentOf(loser.Id).Close();
                else
                {
                    var selection = p.Candidates![1].InstanceId;
                    if (p.PlayerId == loser.Id) kept = legends.Single(card => card.InstanceId == selection);
                    _ = table.SubmitAsync(new ChoiceCommand(p.ChoiceView!.Kind, [selection]) { PlayerId = p.PlayerId });
                }
                return;
            }
            if (loser.HasLost) next.TrySetResult(p.PlayerId);
        });
        foreach (var seat in table.Seats)
            await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);

        AssertHiddenHand(await atLoss.Task.WaitAsync(HangGuard.Bound), mode == "retry" ? legendOwner : owner);
        if (mode == "terminal")
            (await table.FullGameTask!.WaitAsync(HangGuard.Bound)).Winner.Should().BeSameAs(owner);
        else
            (await next.Task.WaitAsync(HangGuard.Bound)).Should().NotBe(loser.Id);

        if (concession is not null) await concession.WaitAsync(HangGuard.Bound);
        loser.HasLost.Should().BeTrue();
        if (mode == "terminal") offered.Should().BeEmpty();
        else if (mode == "retry") offered.Should().Equal((loser.Id, false), (owner.Id, false));
        else if (mode == "conceded") offered.Should().Equal((loser.Id, false), (owner.Id, true));
        else offered.Should().Equal((loser.Id, false));

        if (mode == "owned")
        {
            deaths.Should().ContainSingle().Which.Move.Card.Should().NotBeSameAs(kept);
            legends.Should().OnlyContain(card => card.HasLeftTheGame);
        }
        if (mode is "answered" or "disconnected" or "retry")
        {
            deaths.Should().ContainSingle().Which.LoserFlagged.Should().BeTrue();
            legends.Should().ContainSingle(card => card.Zone == ZoneType.Battlefield && card.Controller == legendOwner);
            if (mode != "disconnected") kept!.Zone.Should().Be(ZoneType.Battlefield);
        }
        if (mode == "conceded")
        {
            table.Game.Departures.Single().Reason.Should().Be(LeaveReason.Conceded);
            // The returned legends conflict in their owner's next check, after the separate concession.
            offered.Count(p => p.Seat == loser.Id).Should().Be(1);
        }
    }

    [Fact]
    public async Task ASecondObserverDoesNotReceiveAPromptForASeatThatConcedesInTheFirst()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(2));
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
        Task? concession = null;
        using var first = table.SubscribePrompts(p => concession ??= table.ConcedeAsync(p.PlayerId));
        var secondCalls = 0;
        using var second = table.SubscribePrompts(_ => secondCalls++);

        await table.SubmitAsync(new MulliganCommand(true) { PlayerId = table.Seats[0].Id }).WaitAsync(HangGuard.Bound);
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        secondCalls.Should().Be(0);
        (await table.FullGameTask!).Winner.Should().BeSameAs(table.Seats[0]);
    }

    [Fact]
    public async Task DepartureWithPriorityElsewhereDisposesOfTheLeaversStackObjects()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var (holder, leaver, owner) = (table.Seats[0], table.Seats[1], table.Seats[2]);
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
        foreach (var seat in table.Seats)
            await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        var owned = new Creature("Owned spell", "{1}", 1, 1);
        var borrowed = new Creature("Borrowed spell", "{1}", 1, 1);
        owned.SetOwner(leaver);
        borrowed.SetOwner(owner);
        using var gameScope = table.Game.EnterScope();
        // CR 800.4a: one card leaves, one ability ceases, one card is exiled.
        using (EngineFlow.Enter(table.Game))
        {
            table.Place(leaver, owned, ZoneType.Stack);
            table.Place(owner, borrowed, ZoneType.Stack);
            foreach (var card in new[] { owned, borrowed })
            {
                card.SetController(leaver);
                card.MarkFaceDown();
                table.LiveStack.Push(new Majik.Core.Spells.Spell(card, leaver));
            }
            table.LiveStack.Push(new TriggeredAbility(owned, leaver,
                new EventTriggerCondition<LifeChangedEvent>((_, _) => true)));
        }
        var alias = owned.FaceDownId;
        List<EventEnvelope> history = [];
        using var capture = table.SubscribeEnvelopes(history.Add);
        table.RemoteAgentOf(holder.Id).HasPending.Should().BeTrue();
        await ConcedeUntilTheNextPromptAsync(table, leaver);

        table.LiveStack.IsEmpty.Should().BeTrue();
        foreach (var seat in table.Seats) table.GetStateFor(seat.Id)!.Stack.Should().BeEmpty();
        owned.HasLeftTheGame.Should().BeTrue();
        borrowed.Zone.Should().Be(ZoneType.Exile);
        var reveal = history.Single(e => e.Public.Type == nameof(CardMovedEvent)
            && e.Public.Payload.TryGetProperty("revealedCardId", out var id) && id.GetGuid() == owned.InstanceId);
        reveal.PerPlayer![leaver.Id].Should().BeSameAs(reveal.Spectator);
        foreach (var dto in reveal.PerPlayer.Values)
        {
            dto.Payload.GetProperty("cardId").GetGuid().Should().Be(alias!.Value);
            dto.Payload.GetProperty("revealedCardId").GetGuid().Should().Be(owned.InstanceId);
            dto.Payload.GetProperty("revealedName").GetString().Should().Be(owned.Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFaceDownPermanentAcrossAControlChangeUsesCurrentSight(bool controlEffect)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var (owner, leaver, other) = (table.Seats[0], table.Seats[1], table.Seats[2]);
        var card = new Creature("Hidden creature", "{1}", 1, 1);
        card.SetOwner(owner);
        table.Place(controlEffect ? owner : leaver, card, ZoneType.Battlefield);
        card.MarkFaceDown();
        var alias = card.FaceDownId;
        if (controlEffect) table.Services.Effects.Register(ControlEffects.Gain(card, leaver));
        List<EventEnvelope> history = [];
        using var events = table.SubscribeEnvelopes(history.Add);
        table.GetStateFor(leaver.Id)!.Players.SelectMany(p => p.Battlefield.Cards).Single()
            .FaceDownCard!.Name.Should().Be(card.PrintedName);
        await table.StartAsync();
        await ConcedeUntilTheNextPromptAsync(table, leaver);

        if (controlEffect)
        {
            card.Controller.Should().BeSameAs(owner);
            Seat(table.GetStateFor(owner.Id)!, owner).Battlefield.Cards.Single().FaceDownCard!.Name.Should().Be(card.PrintedName);
            foreach (var viewer in new[] { leaver, other })
            {
                var shown = Seat(table.GetStateFor(viewer.Id)!, owner).Battlefield.Cards.Single();
                shown.InstanceId.Should().Be(alias!.Value);
                shown.FaceDownCard.Should().BeNull();
            }
        }
        else
        {
            card.Zone.Should().Be(ZoneType.Exile);
            var reveal = history.Single(e => e.Public.Type == nameof(CardMovedEvent)
                && e.Public.Payload.TryGetProperty("revealedCardId", out var id) && id.GetGuid() == card.InstanceId);
            reveal.Spectator!.Payload.GetProperty("revealedName").GetString().Should().Be(card.Name);
            reveal.PerPlayer![leaver.Id].Payload.GetRawText().Should().Be(reveal.Spectator.Payload.GetRawText());
        }
    }

    [Fact]
    public async Task DepartureReturnsTurnDecisionsToTheControlledPlayer()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var (owner, _, leaver) = (table.Seats[0], table.Seats[1], table.Seats[2]);
        table.Services.ControlPlayers.GrantControl(leaver, owner);
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
        foreach (var seat in table.Seats)
            await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        table.Services.ControlPlayers.ActiveController.Should().BeSameAs(leaver);
        using var look = HandReveals.ShowTo(leaver, owner.Zones.Hand.GetCards());
        var next = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var prompts = table.SubscribePrompts(p => next.TrySetResult(p.PlayerId));

        await table.ConcedeAsync(leaver.Id).WaitAsync(HangGuard.Bound);

        (await next.Task.WaitAsync(HangGuard.Bound)).Should().Be(owner.Id);
        table.Services.ControlPlayers.HasActiveControl.Should().BeFalse();
        AssertHiddenHand(table.GetStateFor(leaver.Id)!, owner);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task SaveReplayKeepsTheTrustedPositionAndRebuildsRecipientVisibility(int seats)
    {
        List<IDisposable> looks = [];
        GameFacade Create()
        {
            var facade = GameFacade.Create(FacadeSeats.Table(seats));
            var owner = facade.Seats[1];
            var lookedAt = owner.Zones.Library.GetCards().First();
            facade.Place(owner, lookedAt, ZoneType.Hand);
            looks.Add(HandReveals.ShowTo(facade.Seats[0], [lookedAt]));
            return facade;
        }
        static GameSnapshot RoundTrip(GameFacade facade) =>
            JsonSerializer.Deserialize<GameSnapshot>(Json(facade.SaveSnapshot()))!;
        try
        {
            using var table = Create();
            await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
            foreach (var seat in table.Seats)
                await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
            var (leaver, owner) = (table.Seats[0], table.Seats[1]);
            var before = RoundTrip(table);
            using var replayBefore = await GameFacade.FromSnapshot(before, Create).WaitAsync(HangGuard.Bound);
            Seat(replayBefore.GetStateFor(replayBefore.Seats[0].Id)!, replayBefore.Seats[1]).Hand.Cards
                .Should().ContainSingle(c => c.Name == FacadeSeats.LandOf(1) && c.IsRevealed);

            var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var prompts = table.SubscribePrompts(_ => next.TrySetResult());
            await table.ConcedeAsync(leaver.Id).WaitAsync(HangGuard.Bound);
            await next.Task.WaitAsync(HangGuard.Bound);
            await replayBefore.ConcedeAsync(replayBefore.Seats[0].Id).WaitAsync(HangGuard.Bound);
            var after = RoundTrip(table);
            using var replayAfter = await GameFacade.FromSnapshot(after, Create).WaitAsync(HangGuard.Bound);
            foreach (var game in new[] { table, replayBefore, replayAfter })
            {
                var seat = game.Seats[0];
                var other = game.Seats[1];
                AssertHiddenHand(game.GetStateFor(seat.Id)!, other);
                Seat(game.GetState(), other).Hand.Cards.Should().NotBeEmpty()
                    .And.OnlyContain(c => c.Name == FacadeSeats.LandOf(1));
                Json(RoundTrip(game)).Should().Contain(FacadeSeats.LandOf(1));
            }
            AssertHiddenHand(table.GetStateFor(leaver.Id)!, owner);
        }
        finally
        {
            foreach (var look in looks) look.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFinalLossKeepsOwnHandsAndMasksOtherPrivateInformation(bool draw)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var (alice, bob, carol) = (table.Seats[0], table.Seats[1], table.Seats[2]);
        var startingCard = new Land(FacadeSeats.LandOf(1));
        startingCard.SetOwner(bob);
        table.Place(bob, startingCard, ZoneType.Hand);
        await table.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(6052));
        if (!draw)
        {
            foreach (var seat in table.Seats)
                await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
            await table.ConcedeAsync(carol.Id).WaitAsync(HangGuard.Bound);
        }
        using var look = HandReveals.ShowTo(alice, bob.Zones.Hand.GetCards());
        if (draw)
        {
            // CR 104.4a: the simultaneous result leaves all three hands on the board.
            table.EventBus.Subscribe<PriorityReceivedEvent>(_ =>
            {
                if (alice.IsInGame) table.Game.Leave(table.Seats, LeaveReason.Lost);
            });
            foreach (var seat in table.Seats)
                await table.SubmitAsync(new MulliganCommand(true) { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }
        else await table.ConcedeAsync(alice.Id).WaitAsync(HangGuard.Bound);
        var result = await table.FullGameTask!.WaitAsync(HangGuard.Bound);

        result.Winner.Should().Be(draw ? null : bob);
        var final = await Task.Run(() => table.GetStateFor(alice.Id)!);
        final.PriorityPlayerId.Should().BeNull();
        Seat(final, alice).Hand.Cards.Should().NotBeEmpty().And.OnlyContain(c => c.Name == FacadeSeats.LandOf(0));
        AssertHiddenHand(final, bob);
        final.Players.SelectMany(p => p.Library.Cards).Should().OnlyContain(c => c.Name == "(hidden)");
        var otherView = table.GetStateFor(bob.Id)!;
        Seat(otherView, bob).Hand.Cards.Should().NotBeEmpty().And.OnlyContain(c => c.Name == FacadeSeats.LandOf(1));
        AssertHiddenHand(otherView, alice);
        var save = await Task.Run(table.SaveSnapshot);
        Json(save.State).Should().Be(Json(table.GetState()));
    }

    [Fact]
    public void DetachedAndCopiedPlayersNeverResolveToTheTrustedViewer()
    {
        using var table = new TestGame(carol: new());
        var card = table.Place(table.Bob, "Lightning Bolt", ZoneType.Hand);
        using var sourceLook = HandReveals.ShowTo(table.Carol, [card]);
        var copy = GameStateCloner.Clone(table.Players);
        var owner = copy.PlayerMap[table.Bob];
        var leaver = copy.PlayerMap[table.Carol];
        leaver.HasLost = true;
        leaver.Game!.Spectator.Should().BeNull();
        AssertHiddenHand(StateSnapshotter.Snapshot(Guid.Empty, 1, null, owner,
            leaver.Game.Players, leaver.Game.Services.Stack, leaver), owner);

        using var detachedTable = new TestGame();
        var detached = detachedTable.Game.Spectator!;
        detached.Game.Should().BeNull();
        using var detachedLook = HandReveals.ShowTo(detached, [card]);
        detached.MarkLost();
        AssertHiddenHand(StateSnapshotter.Snapshot(Guid.Empty, 1, null, table.Bob,
            table.Players, table.Services.Stack, detached), table.Bob);
    }
}
