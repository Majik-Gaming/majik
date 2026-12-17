using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4777 — a <see cref="GameFacade"/> seats 2 to 5 players in a list addressed by
/// player id (CR 800.1: a multiplayer game is one that begins with more than two
/// players). Two seats are the smallest table, not a special case.
/// </summary>
[Collection(FuzzCollection.Name)] // serial: shares the full-game driver model
[Trait("Category", "Guard")]
public sealed class FacadeSeatListTests
{
    private static GameFacade Table(int seats) => GameFacade.Create(FacadeSeats.Table(seats));

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Create_SeatsEveryPlayer_AddressableById(int seats)
    {
        var facade = Table(seats);

        facade.Seats.Should().HaveCount(seats);
        facade.Seats.Select(p => p.Id).Should().OnlyHaveUniqueItems();
        facade.ActivePlayerId.Should().Be(facade.Seats[0].Id);
        foreach (var player in facade.Seats)
        {
            var view = facade.GetStateFor(player.Id)!;
            view.YouPlayerId.Should().Be(player.Id);
            view.Players.Select(p => p.Id).Should().Equal(facade.Seats.Select(p => p.Id));
            facade.IsHumanSeat(player.Id).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void Create_RefusesATableThatSize(int seats)
    {
        var create = () => Table(seats);

        create.Should().Throw<ArgumentException>().WithMessage("*2 to 5 players*");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task ReplaceAgent_ReplacesThatSeatOnly(int seats)
    {
        var facade = Table(seats);
        var replaced = facade.Seats[seats - 1];
        var agent = new DeterministicBotAgent();

        facade.ReplaceAgent(replaced.Id, agent);

        using var scope = facade.Game.EnterScope();
        AgentRegistry.Registered(replaced).Should().BeSameAs(agent);
        foreach (var player in facade.Seats)
        {
            facade.IsHumanSeat(player.Id).Should().Be(!ReferenceEquals(player, replaced));
        }
        await facade.Invoking(f => f.SubmitAsync(new PassPriorityCommand { PlayerId = replaced.Id }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*bot seat*");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void PopulateSideboard_ById_FillsThatSeatOnly(int seats)
    {
        var facade = Table(seats);
        var chosen = facade.Seats[2];

        facade.PopulateSideboard(chosen.Id, [new Land("Wastes")]);

        foreach (var player in facade.Seats)
        {
            player.Zones.GetZone(ZoneType.Sideboard).GetCards().Should()
                .HaveCount(ReferenceEquals(player, chosen) ? 1 : 0);
        }
    }

    [Fact]
    public async Task AnUnknownPlayerId_IsNoSeat()
    {
        var facade = Table(3);
        var stranger = Guid.NewGuid();

        facade.GetStateFor(stranger).Should().BeNull();
        facade.IsHumanSeat(stranger).Should().BeFalse();
        facade.Invoking(f => f.ReplaceAgent(stranger, new DeterministicBotAgent())).Should().Throw<ArgumentException>();
        facade.Invoking(f => f.PopulateSideboard(stranger, [new Land("Wastes")])).Should().Throw<ArgumentException>();
        await facade.Invoking(f => f.ConcedeAsync(stranger)).Should().ThrowAsync<ArgumentException>();
        await facade.Invoking(f => f.SubmitAsync(new PassPriorityCommand { PlayerId = stranger }))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(5, 3)]
    public async Task FullGame_TurnOrderIsTheSeatOrder_FromTheFirstPlayerSlot(int seats, int slot)
    {
        var facade = Table(seats);
        foreach (var player in facade.Seats) facade.ReplaceAgent(player.Id, new DeterministicBotAgent());
        var turns = new List<Guid>();
        facade.EventBus.Subscribe<TurnStartedEvent>(e => turns.Add(e.Player.Id));

        await facade.StartFullGameAsync(firstPlayerSlot: slot, maxTurns: seats + 1, rng: new GameRandom(3));
        await facade.FullGameTask!.WaitAsync(HangGuard.Bound);

        turns.Should().Equal(Enumerable.Range(0, seats + 1).Select(i => facade.Seats[(slot + i) % seats].Id));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void FullGame_RefusesASlotNoSeatHas(int slot)
    {
        var facade = Table(3);

        var start = () => { _ = facade.StartFullGameAsync(firstPlayerSlot: slot); };

        start.Should().Throw<ArgumentOutOfRangeException>();
        facade.FullGameTask.Should().BeNull();
    }

    /// <summary>
    /// Five remote seats play three turns through wire commands. At every prompt
    /// each seat's snapshot, and in every event and prompt delivered to it, a seat
    /// sees its own hidden cards and no other seat's (CR 400.2, 706).
    /// </summary>
    [Fact]
    public async Task FiveRemoteSeats_PlayThreeTurns_AndEachSeesOnlyItsOwnHiddenCards()
    {
        var facade = Table(5);
        var seats = facade.Seats;
        var envelopes = new List<EventEnvelope>();
        using var events = facade.SubscribeEnvelopes(e => { lock (envelopes) envelopes.Add(e); });
        var prompted = new HashSet<Guid>();
        var promptsAfterMulligans = 0;

        var result = await PlayAsync(facade, maxTurns: 3, onPrompt: prompt =>
        {
            prompted.Add(prompt.PlayerId);
            var wire = JsonSerializer.Serialize(prompt);
            foreach (var (other, index) in seats.Select((p, i) => (p, i)).Where(x => x.p.Id != prompt.PlayerId))
            {
                wire.Should().NotContain(FacadeSeats.LandOf(index), "a prompt carries the cards of its own seat only");
                foreach (var card in HiddenCards(other)) wire.Should().NotContain(card.InstanceId.ToString());
            }

            // Every hand is drawn once the mulligans are over.
            var handsDrawn = !prompt.ExpectedKinds.Contains(nameof(MulliganCommand));
            if (handsDrawn) promptsAfterMulligans++;

            // Read off the engine flow: the published view of each seat.
            for (var v = 0; v < seats.Count; v++)
            {
                var view = facade.GetStateFor(seats[v].Id)!;
                view.YouPlayerId.Should().Be(seats[v].Id);
                for (var p = 0; p < seats.Count; p++)
                {
                    var shown = view.Players[p];
                    shown.Library.Cards.Should().OnlyContain(c => c.Name == "(hidden)" && c.InstanceId == Guid.Empty);
                    if (handsDrawn) shown.Hand.Cards.Should().NotBeEmpty();
                    shown.Hand.Cards.Should().OnlyContain(c => p == v
                        ? c.Name == FacadeSeats.LandOf(p) && c.InstanceId != Guid.Empty
                        : c.Name == "(hidden)" && c.InstanceId == Guid.Empty);
                }
            }
        });

        result.TurnsPlayed.Should().Be(3);
        result.Winner.Should().BeNull();
        prompted.Should().BeEquivalentTo(seats.Select(p => p.Id));
        promptsAfterMulligans.Should().BeGreaterThan(0);

        var masked = envelopes.Where(e => e.PerPlayer is not null).ToList();
        masked.Count(e => e.Public.Type == nameof(CardDrawnEvent)).Should().BeGreaterThan(0);
        foreach (var envelope in masked)
        {
            envelope.PerPlayer!.Keys.Should().BeEquivalentTo(seats.Select(p => p.Id));
            if (envelope.Public.Type == nameof(CardMovedEvent)
                && envelope.Spectator!.Payload.TryGetProperty("arrival", out var arrival)
                && arrival.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                envelope.Spectator.Payload.TryGetProperty("departure", out var departure).Should().BeFalse();
                continue; // Drawing and the public arrival of a card discarded from a hidden hand differ.
            }
            var owner = Enumerable.Range(0, seats.Count)
                .Where(i => envelope.Public.Payload.ToString()!.Contains(FacadeSeats.LandOf(i)))
                .ToList();
            foreach (var i in owner)
            {
                envelope.Spectator!.Payload.ToString().Should().NotContain(FacadeSeats.LandOf(i));
                foreach (var (viewer, v) in seats.Select((p, v) => (p, v)))
                {
                    var payload = envelope.PerPlayer[viewer.Id].Payload.ToString();
                    if (v == i) payload.Should().Contain(FacadeSeats.LandOf(i), "a player sees their own card");
                    else payload.Should().NotContain(FacadeSeats.LandOf(i), "CR 706 — the card is hidden from others");
                }
            }
        }
    }

    [Fact]
    public async Task Concede_BeforeTheGameStarts_WhileTwoOtherPlayersStayIn_ClosesThatSeatOnly()
    {
        // #4778 — CR 800.4: the game goes on (GameFacadeLeavingTests plays it).
        var facade = Table(3);
        var conceder = facade.Seats[0];

        await facade.ConcedeAsync(conceder.Id).WaitAsync(HangGuard.Bound);

        conceder.HasLost.Should().BeTrue("CR 104.3a");
        facade.RemoteAgentOf(conceder.Id).IsClosed.Should().BeTrue();
        facade.RemoteAgentOf(facade.Seats[1].Id).IsClosed.Should().BeFalse();
        facade.RemoteAgentOf(facade.Seats[2].Id).IsClosed.Should().BeFalse();
        facade.Standing.Winner.Should().BeNull("two players are still in the game");
    }

    [Fact]
    public async Task Concede_WithOneOtherPlayerLeft_EndsTheGameForThatPlayer()
    {
        var facade = Table(3);
        var seats = facade.Seats;
        await facade.StartFullGameAsync(maxTurns: 3, rng: new GameRandom(5));
        seats[2].MarkLost(); // as a state-based loss would

        await facade.ConcedeAsync(seats[0].Id).WaitAsync(HangGuard.Bound);

        var result = await facade.FullGameTask!.WaitAsync(HangGuard.Bound);
        result.Winner.Should().BeSameAs(seats[1], "CR 104.2a — the one player left wins");
        seats[0].HasLost.Should().BeTrue();
        foreach (var player in seats) facade.RemoteAgentOf(player.Id).IsClosed.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task SaveSnapshot_ListsTheSeats_AndReplaysFromThem(int seats)
    {
        using var original = Table(seats);
        await PlayAsync(original, maxTurns: 2);
        var snapshot = original.SaveSnapshot();

        snapshot.SeatIds.Should().Equal(original.Seats.Select(p => p.Id));
        var json = JsonSerializer.Serialize(snapshot);
        json.Should().NotContain("AliceId").And.NotContain("BobId");

        await AssertReplayAsync(original, JsonSerializer.Deserialize<GameSnapshot>(json)!);
    }

    [Fact]
    public async Task ASnapshotSavedWithTwoSeatNames_StillReplays()
    {
        using var original = Table(2);
        await PlayAsync(original, maxTurns: 2);
        var json = JsonNode.Parse(JsonSerializer.Serialize(original.SaveSnapshot()))!.AsObject();
        json.Remove("SeatIds").Should().BeTrue();
        json["AliceId"] = original.Seats[0].Id;
        json["BobId"] = original.Seats[1].Id;

        var old = json.Deserialize<GameSnapshot>()!;
        old.OriginalSeatIds.Should().Equal(original.Seats.Select(p => p.Id));
        await AssertReplayAsync(original, old);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FromSnapshot_RefusesIncompleteOrDuplicateTwoSeatIds(bool duplicate)
    {
        using var original = Table(2);
        var snapshot = original.SaveSnapshot() with
        {
            SeatIds = null,
            AliceId = original.Seats[0].Id,
            BobId = duplicate ? original.Seats[0].Id : Guid.Empty,
        };
        var built = false;

        var replay = () => GameFacade.FromSnapshot(snapshot, () =>
        {
            built = true;
            return Table(2);
        });

        await replay.Should().ThrowAsync<InvalidOperationException>().WithMessage(GameSnapshot.DifferentVersionMessage);
        built.Should().BeFalse();
    }

    [Fact]
    public async Task FromSnapshot_RefusesATableOfAnotherSize()
    {
        var snapshot = Table(3).SaveSnapshot();

        var replay = () => GameFacade.FromSnapshot(snapshot, () => Table(2));

        await replay.Should().ThrowAsync<ArgumentException>().WithMessage("*3 seats*2*");
    }

    /// <summary>
    /// The API names two players only in the two-seat conveniences of
    /// <c>GameFacade.TwoSeats.cs</c> (until Majik-Gaming-LLC/majik.client#188) and in the
    /// two fields an old snapshot is read from. Everything else takes a player id.
    /// </summary>
    [Fact]
    public void TheApi_NamesTwoPlayersOnlyInTheTwoSeatConveniences()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        static bool Named(string? name) => name is not null && !name.StartsWith('<')
            && (name.Contains("alice", StringComparison.OrdinalIgnoreCase)
                || name.Contains("bob", StringComparison.OrdinalIgnoreCase));

        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in typeof(GameFacade).Assembly.GetTypes().Where(t => !t.Name.Contains('<')))
        {
            foreach (var member in type.GetMembers(all))
            {
                if (member is MethodInfo { IsSpecialName: true }) continue;
                if (Named(member.Name)) found.Add($"{type.Name}.{member.Name}");
                if (member is not MethodBase method) continue;
                foreach (var parameter in method.GetParameters().Where(p => Named(p.Name)))
                {
                    found.Add($"{type.Name}.{method.Name}({parameter.Name})");
                }
            }
        }

        found.Should().BeEquivalentTo(
            "GameFacade.Alice", "GameFacade.Bob",
            "GameFacade.ReplaceAliceAgent", "GameFacade.ReplaceBobAgent",
            "GameFacade.Create(aliceName)", "GameFacade.Create(bobName)",
            "GameFacade.Create(aliceDeck)", "GameFacade.Create(bobDeck)",
            "GameSnapshot.AliceId", "GameSnapshot.BobId");
    }

    private static IEnumerable<ICard> HiddenCards(Player player) =>
        player.Zones.GetZone(ZoneType.Hand).GetCards().Concat(player.Zones.GetZone(ZoneType.Library).GetCards());

    /// <summary>What a replay has to reproduce: ids are minted anew.</summary>
    private static IEnumerable<string> Shape(GameFacade facade) => facade.GetState().Players.Select(p =>
        $"{p.Name} {p.Life} hand:{p.Hand.Cards.Count} library:{p.Library.Cards.Count} "
        + $"graveyard:{string.Join(',', p.Graveyard.Cards.Select(c => c.Name))}");

    private static async Task AssertReplayAsync(GameFacade original, GameSnapshot snapshot)
    {
        using var lifetime = new CancellationTokenSource();
        GameFacade? replaying = null;
        var replay = GameFacade.FromSnapshot(
            snapshot, () => Table(original.Seats.Count), f => replaying = f, lifetime.Token);
        try
        {
            await replay.WaitAsync(HangGuard.Bound);
        }
        catch (TimeoutException) when (!replay.IsCompleted)
        {
            await lifetime.CancelAsync();
            throw HangGuard.Hung($"the replay to settle, {replaying?.Log.Count ?? 0} of {snapshot.Log.Count} saved commands applied");
        }

        using var rebuilt = await replay;
        try
        {
            rebuilt.Log.Count.Should().Be(snapshot.Log.Count, "the replay must settle after applying every saved command");
            Shape(rebuilt).Should().Equal(Shape(original));
        }
        finally
        {
            await CancelAndJoinAsync(rebuilt, lifetime);
        }
    }

    /// <summary>Every seat keeps its hand, passes, and discards the first cards at cleanup.</summary>
    private static async Task<Majik.Core.Game.GameDriver.GameResult> PlayAsync(
        GameFacade facade, int maxTurns, Action<PromptDto>? onPrompt = null)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        using var lifetime = new CancellationTokenSource(HangGuard.Bound);
        var answered = 0;
        try
        {
            await facade.StartFullGameAsync(maxTurns: maxTurns, rng: new GameRandom(11), ct: lifetime.Token)
                .WaitAsync(lifetime.Token);
            var game = facade.FullGameTask!;

            while (!game.IsCompleted)
            {
                var read = prompts.Reader.WaitToReadAsync(lifetime.Token).AsTask();
                if (await Task.WhenAny(read, game) == game) break;
                await read;
                if (!prompts.Reader.TryRead(out var prompt)) continue;
                onPrompt?.Invoke(prompt);

                GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(Keep: true)
                    : CleanupDiscardAnswer.For(prompt) is { } discard ? discard
                    : new PassPriorityCommand();
                // SubmitAsync does not watch its token while the game runs.
                await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }, lifetime.Token)
                    .WaitAsync(lifetime.Token);
                answered++;
            }

            return await game.WaitAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            throw HangGuard.Hung($"the game to finish, {answered} prompts answered");
        }
        finally
        {
            await CancelAndJoinAsync(facade, lifetime);
        }
    }

    private static async Task CancelAndJoinAsync(GameFacade facade, CancellationTokenSource lifetime)
    {
        var running = facade.FullGameTask is { IsCompleted: false };
        await lifetime.CancelAsync();
        if (facade.FullGameTask is not { } game) return;
        try
        {
            await game.WaitAsync(HangGuard.Bound);
        }
        catch (OperationCanceledException) when (running && game.IsCanceled)
        {
            // Cancellation releases a game waiting for input after the last assertion.
        }
    }
}
