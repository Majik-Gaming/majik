using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OptionalChapterTargetReplayTests
{
    private const string Saga = "Balance of Terror";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkDuringTargetChoiceAndReplayThroughTheSameTurnsEndStep(int seats)
    {
        const int seed = 348736817;
        GameFacade Position()
        {
            var game = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
                [new Seat(Battlefield: ["Forest", "Island"]), new Seat(),
                    .. (seats == 4 ? new[] { new Seat(Battlefield: ["Swamp"]), new Seat() } : [])]).Facade;
            var saga = (Permanent)game.Game.CreateCard(game.Alice, Saga);
            saga.Counters.Add(CounterType.Lore, 2);
            StartingPosition.Put(game, game.Alice, saga, ZoneType.Battlefield);
            if (seats == 4)
            {
                using var scope = game.Game.EnterScope();
                Find(game, "Swamp").ChangeController(game.Alice);
            }
            return game;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        var choice = await Latest(prompts);
        while (choice.TargetsView is null)
            choice = await Answer(live, prompts, choice, SnapshotReplayTests.NextCommand(live, choice));
        Assert.DoesNotContain(choice.Candidates!, candidate => candidate.InstanceId == Find(live, Saga).InstanceId);
        var before = Fingerprint(live);

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var fork = await Restore(Save(live), forkPrompts))
        {
            var forkChoice = await Latest(forkPrompts);
            Assert.Equal(choice.Candidates!.Select(candidate => candidate.InstanceId),
                forkChoice.Candidates!.Select(candidate => candidate.InstanceId));
            var next = await Answer(fork, forkPrompts, forkChoice, new ChooseTargetsCommand([Find(fork, "Forest").InstanceId]));
            await Finish(fork, forkPrompts, next, "Forest");
        }
        Assert.Equal(before, Fingerprint(live));

        if (seats == 4)
        {
            var leaving = Find(live, "Swamp").InstanceId;
            Assert.Contains(choice.Candidates!, candidate => candidate.InstanceId == leaving);
            await live.ConcedeAsync(live.Seats[2].Id).WaitAsync(HangGuard.Bound);
            choice = await Latest(prompts);
            Assert.DoesNotContain(choice.Candidates!, candidate => candidate.InstanceId == leaving);
        }

        var announced = await Answer(live, prompts, choice, new ChooseTargetsCommand([Find(live, "Island").InstanceId]));
        var stacked = Save(live);
        var expected = await Finish(live, prompts, announced, "Island");
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var replay = await Restore(stacked, replayPrompts))
            Assert.Equal(expected, await Finish(replay, replayPrompts, await Latest(replayPrompts), "Island"));
        await stop.CancelAsync();

        Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> sink) =>
            GameFacade.FromSnapshot(snapshot, Position, game => game.SubscribePrompts(prompt => sink.Writer.TryWrite(prompt)),
                stop.Token).WaitAsync(HangGuard.Bound);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Permanent Find(GameFacade game, string name) => game.Seats
        .SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Latest(Channel<PromptDto> prompts)
    {
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var next)) prompt = next;
        return prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Latest(prompts);
    }

    private static async Task<(ObjectRef Card, string State, string Moves)> Finish(GameFacade game, Channel<PromptDto> prompts,
        PromptDto prompt, string name)
    {
        Assert.Equal(1, game.LiveStack.Count);
        var target = Find(game, name);
        var before = target.Ref;
        var moves = new List<CardMovedEvent>();
        game.Game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == target) moves.Add(move);
        });
        while (moves.Count < 2)
            prompt = await Answer(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        Assert.Equal(new[] { ZoneType.Exile, ZoneType.Battlefield }, moves.Select(move => move.ToZone));
        Assert.NotEqual(before, target.Ref);
        Assert.Contains(game.Alice.Zones.Graveyard.CardsView, card => card.Name == Saga);
        return (target.Ref, Fingerprint(game), string.Join(",", moves.Select(move => (move.FromZone, move.ToZone))));
    }
}
