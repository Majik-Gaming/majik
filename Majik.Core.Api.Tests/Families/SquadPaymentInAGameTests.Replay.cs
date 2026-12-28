using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SquadPaymentInAGameTests
{
    [Fact]
    public async Task ARejectedCountAndACancelledPaymentLeaveNothingAcrossAForkAndReplay()
    {
        const int seed = 702157;
        const string name = "Grizzly Bears";
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);

        var card = Bear(live);
        var first = await Next(prompts);
        while (first.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            first = await Submit(live, prompts, first, SnapshotReplayTests.NextCommand(live, first));
        var ask = await Submit(live, prompts, first, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseXCommand), ask.ExpectedKinds);
        Assert.Contains(nameof(CancelCastCommand), ask.ExpectedKinds);
        Assert.Equal(2, ask.MaxX);
        Assert.Contains("Squad", ask.Label);
        Assert.Contains("{1}{G}", ask.Label);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            live.SubmitAsync(new ChooseXCommand(3) { PlayerId = ask.PlayerId }, stop.Token));
        Assert.Empty(card.SquadPaid);
        Assert.All(live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), land => Assert.False(land.IsTapped));

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => forkPrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var forkAsk = await Next(forkPrompts);
        while (forkPrompts.Reader.TryRead(out var later)) forkAsk = later;
        Assert.Equal(ask.MaxX, forkAsk.MaxX);
        Assert.Equal(ask.Label, forkAsk.Label);

        var pay = await Submit(fork, forkPrompts, forkAsk, new ChooseXCommand(2));
        Assert.Contains(nameof(ChooseManaCommand), pay.ExpectedKinds);
        var recast = await Submit(fork, forkPrompts, pay, new CancelCastCommand());
        Assert.Equal(ZoneType.Hand, Bear(fork).Zone);
        Assert.Empty(Bear(fork).SquadPaid);
        Assert.All(fork.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), land => Assert.False(land.IsTapped));
        var again = await Submit(fork, forkPrompts, recast, LiveTable.Cast(Bear(fork)));
        await Finish(fork, forkPrompts, again, 0);
        Assert.Empty(BattlefieldBear(fork).SquadPaid);
        Assert.Empty(card.SquadPaid);

        var departurePrompts = Channel.CreateUnbounded<PromptDto>();
        using (var departure = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => departurePrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token))
        {
            var departingCard = Assert.IsAssignableFrom<Card>(Assert.Single(departure.LiveStack.BeingCast).Card);
            await departure.ConcedeAsync(departure.Alice.Id).WaitAsync(stop.Token);
            Assert.True(departingCard.HasLeftTheGame);
            Assert.Empty(departingCard.SquadPaid);
        }

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var replayAsk = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) replayAsk = later;
        var liveTrigger = await Pay(live, prompts, ask, 2);
        var replayTrigger = await Pay(replay, replayPrompts, replayAsk, 2);
        Assert.Equal(Assert.IsType<TriggeredAbility>(live.LiveStack.Top).SourceObject,
            Assert.IsType<TriggeredAbility>(replay.LiveStack.Top).SourceObject);
        Assert.Equal(liveTrigger.ExpectedKinds, replayTrigger.ExpectedKinds);
        Assert.Equal(liveTrigger.PlayerId, replayTrigger.PlayerId);

        var stacked = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var stackedPrompts = Channel.CreateUnbounded<PromptDto>();
        using var stackedReplay = await GameFacade.FromSnapshot(stacked, Position,
            facade => facade.SubscribePrompts(prompt => stackedPrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var stackedTrigger = await Next(stackedPrompts);
        while (stackedPrompts.Reader.TryRead(out var later)) stackedTrigger = later;
        Assert.IsType<TriggeredAbility>(stackedReplay.LiveStack.Top);

        var liveEntries = RecordSquadEntries(live);
        var replayEntries = RecordSquadEntries(replay);
        var stackedEntries = RecordSquadEntries(stackedReplay);
        await Resolve(live, prompts, liveTrigger);
        await Resolve(replay, replayPrompts, replayTrigger);
        await Resolve(stackedReplay, stackedPrompts, stackedTrigger);
        Assert.Equal(2, liveEntries.Count);
        Assert.Equal(liveEntries, replayEntries);
        Assert.Equal(liveEntries, stackedEntries);
        Assert.Equal(2, Assert.Single(BattlefieldBear(live).SquadPaid).Times);
        Assert.Equal(2, SquadCopiesInAGameTests.Copies(live.Alice, name).Length);
        foreach (var restored in new[] { replay, stackedReplay })
        {
            Assert.True(BattlefieldBear(live).SquadPaid.SequenceEqual(BattlefieldBear(restored).SquadPaid));
            Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
                StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
        }

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var repo = EmbeddedCardRepository.Shared;
            ICard Shell(string cardName) => DeckCardShellBuilder.Build(repo.GetByName(cardName)!);
            var deck = Enumerable.Repeat("Wastes", 20).ToArray();
            var alice = deck.Concat(Enumerable.Repeat("Forest", 6)).Append(name).Select(Shell).ToArray();
            var fixture = SquadFixture(name, "{1}{G}", "{1}{G}").Build();
            var game = GameFacade.Create(new GameSetup(
                [new SeatSetup("Alice", alice), new SeatSetup("Bob", deck.Select(Shell).ToArray()),
                    new SeatSetup("Carol", deck.Select(Shell).ToArray()), new SeatSetup("Dave", deck.Select(Shell).ToArray())],
                repo, new GameOptions { DefinitionOverrides = new Dictionary<string, CardDefinition> { [name] = fixture } }));
            foreach (var land in game.Alice.Zones.Library.CardsView.Where(c => c.Name == "Forest").ToArray())
                game.Place(game.Alice, land, ZoneType.Battlefield);
            game.Place(game.Alice, game.Alice.Zones.Library.CardsView.Single(c => c.Name == name), ZoneType.Hand);
            return game;
        }

        static List<(Guid Card, int BatchSize)> RecordSquadEntries(GameFacade game)
        {
            var entries = new List<(Guid, int)>();
            game.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true, Name: name } })
                    entries.Add((move.Card.InstanceId, move.Simultaneous?.Moves.Count ?? 1));
            });
            return entries;
        }

        static Card Bear(GameFacade game) => Assert.IsAssignableFrom<Card>(
            Assert.Single(game.Alice.Zones.Hand.CardsView, c => c.Name == name));

        static Card BattlefieldBear(GameFacade game) => Assert.IsAssignableFrom<Card>(
            Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), c => c.Name == name && !c.IsToken));

        async Task Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, int times) =>
            await Resolve(game, queue, await Pay(game, queue, prompt, times));

        async Task<PromptDto> Pay(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, int times)
        {
            prompt = await Submit(game, queue, prompt, new ChooseXCommand(times));
            prompt = await Submit(game, queue, prompt, new ChooseManaCommand([]));
            while (game.LiveStack.Top is Majik.Core.Spells.Spell)
                prompt = await Submit(game, queue, prompt, SnapshotReplayTests.NextCommand(game, prompt));
            return prompt;
        }

        async Task Resolve(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
        {
            while (!game.LiveStack.IsEmpty)
                prompt = await Submit(game, queue, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }

        async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token);
            return await Next(queue);
        }

        ValueTask<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync(stop.Token);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [ExpectsContainedFault]
    public async Task ASearchThatStopsLeavesSquadOpenForAnExactAnswer(int? stateLimit, bool fourSeats)
    {
        const string name = "Grizzly Bears";
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var diagnostics = EngineDiagnostics.Collect();
        var repo = EmbeddedCardRepository.Shared;
        ICard Shell(string cardName) => DeckCardShellBuilder.Build(repo.GetByName(cardName)!);
        var deck = Enumerable.Repeat("Wastes", 20).ToArray();
        string[] lands = ["Forest", "Forest", "Unknown Shores", "Unknown Shores"];
        var seats = new List<SeatSetup>
        {
            new("Alice", deck.Concat(lands).Append(name).Select(Shell).ToArray()),
            new("Bob", deck.Select(Shell).ToArray()),
        };
        if (fourSeats)
        {
            seats.Add(new("Carol", deck.Select(Shell).ToArray()));
            seats.Add(new("Dan", deck.Select(Shell).ToArray()));
        }
        using var game = GameFacade.Create(new GameSetup(seats,
            repo, new GameOptions
            {
                DefinitionOverrides = new Dictionary<string, CardDefinition> { [name] = SquadFixture(name, "{U}", "{U}").Build() },
                OrderedManaSearchStateLimit = stateLimit,
            }));
        foreach (var land in game.Alice.Zones.Library.CardsView.Where(c => c.Name != "Wastes" && c.Name != name).ToArray())
            game.Place(game.Alice, land, ZoneType.Battlefield);
        var card = game.Alice.Zones.Library.CardsView.Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(1), ct: stop.Token);
        var ask = await prompts.Reader.ReadAsync(stop.Token);
        while (ask.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
        {
            await game.SubmitAsync(SnapshotReplayTests.NextCommand(game, ask) with { PlayerId = ask.PlayerId }, stop.Token);
            ask = await prompts.Reader.ReadAsync(stop.Token);
        }
        await game.SubmitAsync(LiveTable.Cast(card) with { PlayerId = ask.PlayerId }, stop.Token);
        ask = await prompts.Reader.ReadAsync(stop.Token);

        Assert.Contains(nameof(ChooseXCommand), ask.ExpectedKinds);
        Assert.Equal(stateLimit is null ? 1 : (int?)null, ask.MaxX);
        await game.SubmitAsync(new ChooseXCommand(1) { PlayerId = ask.PlayerId }, stop.Token);
        ask = await prompts.Reader.ReadAsync(stop.Token);
        var ids = game.Alice.Zones.Battlefield.GetCards().Where(card => lands.Contains(card.Name))
            .Select(card => card.InstanceId).ToList();
        await game.SubmitAsync(new ChooseManaCommand(ids) { PlayerId = ask.PlayerId }, stop.Token);
        _ = await prompts.Reader.ReadAsync(stop.Token);
        Assert.Equal(1, Assert.Single(Assert.IsAssignableFrom<Majik.Core.Spells.Spell>(game.LiveStack.Top).SquadPaid).Times);
        Assert.Equal(stateLimit is null, diagnostics.Faults.Count == 0);
    }
}
