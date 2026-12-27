using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OpponentTokenBatchInAGameTests
{
    [Fact]
    public async Task AChapterOnTheStackReplaysAfterTheActivePlayerConcedes()
    {
        const int seed = 909;
        static GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(), new Seat(), new Seat(), new Seat());
            var chapter = ChapterSagaGame.Build(Saga, table.Alice);
            StartingPosition.Put(table.Facade, table.Alice, chapter, ZoneType.Battlefield);
            using (table.Facade.Game.EnterScope())
                CountersService.Add(chapter, CounterType.Lore, 2, eventBus: table.Facade.EventBus);
            Assert.Equal(1, table.Facade.Triggers.PendingCount);
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var entries = new List<ObjectRef>();
        Observe(live, entries);

        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Count == 0) prompt = await Advance(live, prompts, prompt);
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
        var expected = await Finish(live, prompts);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replayEntries = new List<ObjectRef>();
        using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
        {
            facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next));
            Observe(facade, replayEntries);
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(JsonSerializer.Serialize(prompt.LegalActions), JsonSerializer.Serialize(restored.LegalActions));

        await replay.ConcedeAsync(replay.Bob.Id).WaitAsync(HangGuard.Bound);
        Assert.Equal(expected, await Finish(replay, replayPrompts));
        Assert.Equal(2, entries.Count);
        Assert.Equal(entries, replayEntries);

        static void Observe(GameFacade game, List<ObjectRef> observed) =>
            game.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } token)
                    observed.Add(token.Ref);
            });

        static Task<PromptDto> Next(Channel<PromptDto> source) =>
            source.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Advance(GameFacade game, Channel<PromptDto> source, PromptDto next)
        {
            await game.SubmitAsync(SnapshotReplayTests.NextCommand(game, next) with { PlayerId = next.PlayerId })
                .WaitAsync(HangGuard.Bound);
            return await Next(source);
        }

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> source)
        {
            var next = await Next(source);
            while (game.LiveStack.Count > 0) next = await Advance(game, source, next);
            Assert.Equal(2, Tokens(game.Alice).Count());
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
