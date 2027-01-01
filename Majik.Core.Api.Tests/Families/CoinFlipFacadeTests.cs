using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CoinFlipFacadeTests
{
    [Fact]
    public async Task ACallCanBeSavedReplayedAndChangedInAFork()
    {
        const int seed = 705;
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        var ct = timeout.Token;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var listening = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: ct);

        var call = await prompts.Reader.ReadAsync(ct);
        while (call.ModeOptions is not [{ Text: "Heads" }, { Text: "Tails" }])
            call = await Submit(live, prompts, call, SnapshotReplayTests.NextCommand(live, call));
        Assert.Equal(live.Alice.Id, call.PlayerId);
        Assert.Contains(nameof(ChooseModeCommand), call.ExpectedKinds);
        var before = Fingerprint(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var forkTails = await Replay(saved, CoinFace.Tails);
        Assert.Equal(before, Fingerprint(live));

        var liveHeads = await Finish(live, prompts, call, CoinFace.Heads);
        var replayHeads = await Replay(saved, CoinFace.Heads);
        Assert.Equal(liveHeads, replayHeads);
        Assert.Equal(liveHeads.Face, forkTails.Face);
        Assert.NotEqual(liveHeads.Won, forkTails.Won);
        Assert.Equal(3, Math.Abs(liveHeads.Life - forkTails.Life));
        await ConcedeDuringCall(saved);
        Assert.Equal(liveHeads.State, Fingerprint(live));

        async Task ConcedeDuringCall(GameSnapshot snapshot)
        {
            using var forkIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var game = await GameFacade.FromSnapshot(snapshot, Position, ct: ct).WaitAsync(ct);
            var flips = new List<CoinFlippedEvent>();
            game.EventBus.Subscribe<CoinFlippedEvent>(flips.Add);
            await game.ConcedeAsync(game.Alice.Id).WaitAsync(ct);
            Assert.True(game.Alice.HasLost);
            Assert.Empty(flips);
        }

        async Task<(CoinFace Face, bool Won, int Life, string State)> Replay(GameSnapshot snapshot, CoinFace side)
        {
            using var forkIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var channel = Channel.CreateUnbounded<PromptDto>();
            using var game = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt)), ct).WaitAsync(ct);
            var restored = await channel.Reader.ReadAsync(ct);
            while (channel.Reader.TryRead(out var pending)) restored = pending;
            Assert.Equal(game.Alice.Id, restored.PlayerId);
            Assert.Equal(call.ModeOptions!.Select(option => option.Text), restored.ModeOptions!.Select(option => option.Text));
            Assert.Equal(before, Fingerprint(game));
            return await Finish(game, channel, restored, side);
        }

        async Task<(CoinFace Face, bool Won, int Life, string State)> Finish(
            GameFacade game, Channel<PromptDto> channel, PromptDto question, CoinFace side)
        {
            var results = new List<CoinFlippedEvent>();
            game.EventBus.Subscribe<CoinFlippedEvent>(results.Add);
            var envelopes = new List<EventEnvelope>();
            using var eventSubscription = game.SubscribeEnvelopes(envelope =>
            {
                if (envelope.Public.Type == nameof(CoinFlippedEvent)) envelopes.Add(envelope);
            });
            await Submit(game, channel, question, new ChooseModeCommand((int)side));
            var flip = Assert.Single(results);
            Assert.Equal(side, flip.Call);
            Assert.Same(game.Alice, flip.Flipper);
            Assert.Equal(flip.Call == flip.Face, flip.Won);
            var envelope = Assert.Single(envelopes);
            Assert.Null(envelope.PerPlayer);
            var payload = envelope.Public.Payload;
            Assert.Equal(new[] { "batch", "call", "face", "flipperId", "index", "won" },
                payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            Assert.Equal(flip.Flipper.Id, payload.GetProperty("flipperId").GetGuid());
            Assert.Equal(flip.Batch, payload.GetProperty("batch").GetInt64());
            Assert.Equal(flip.Index, payload.GetProperty("index").GetInt32());
            Assert.Equal(side.ToString(), payload.GetProperty("call").GetString());
            Assert.Equal(flip.Face.ToString(), payload.GetProperty("face").GetString());
            Assert.Equal(flip.Won, payload.GetProperty("won").GetBoolean());
            return (flip.Face, flip.Won!.Value, game.Alice.LifeTotal, Fingerprint(game));
        }

        async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }, ct).WaitAsync(ct);
            return await channel.Reader.ReadAsync(ct);
        }

        static GameFacade Position() =>
            LiveTable.Create(new Seat(Battlefield: ["Mana Crypt"]), new Seat(), new Seat()).Facade;
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
