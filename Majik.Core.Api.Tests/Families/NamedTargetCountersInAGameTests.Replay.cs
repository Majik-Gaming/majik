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
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NamedTargetCountersInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PendingChoiceCanForkAndTheStackedChoiceReplays(int seats)
    {
        const int seed = 352461831;
        GameFacade Position()
        {
            var table = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
                [new Seat(Battlefield: ["Coretapper", "Sol Ring"]), new Seat(Battlefield: ["Ornithopter"]),
                    .. (seats == 4 ? new[] { new Seat(Battlefield: ["Mind Stone"]), new Seat() } : [])]);
            Find(table.Facade, "Coretapper").ClearSummoningSickness();
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var sent = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => sent.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        var prompt = await Next(sent);
        var source = Find(live, "Coretapper");
        var offered = Placement(source, 1);
        while (prompt.TargetsView is null)
        {
            var command = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.ActivatableAbilities
                .Any(action => action.PermanentInstanceId == source.InstanceId) == true
                ? new ActivateAbilityCommand(source.InstanceId, offered.Id) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, sent, prompt, command);
        }

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var fork = await GameFacade.FromSnapshot(Save(live), Position,
            f => f.SubscribePrompts(p => forkPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound))
        {
            var choice = await Latest(forkPrompts);
            Assert.Equal(prompt.PlayerId, choice.PlayerId);
            Assert.Equal(prompt.Candidates!.Select(c => c.InstanceId), choice.Candidates!.Select(c => c.InstanceId));
            choice = await Answer(fork, forkPrompts, choice, new ChooseTargetsCommand([Find(fork, "Sol Ring").InstanceId]));
            await Finish(fork, forkPrompts, choice, "Sol Ring");
            Assert.Equal(0, Find(live, "Sol Ring").Counters.Count(CounterType.Charge));
            Assert.Equal(0, live.LiveStack.Count);
        }

        if (seats == 4)
        {
            var leaving = Find(live, "Mind Stone");
            Assert.Contains(prompt.Candidates!, c => c.InstanceId == leaving.InstanceId);
            await live.ConcedeAsync(live.Seats[2].Id).WaitAsync(HangGuard.Bound);
            prompt = await Latest(sent);
            Assert.DoesNotContain(prompt.Candidates!, c => c.InstanceId == leaving.InstanceId);
        }

        prompt = await Answer(live, sent, prompt, new ChooseTargetsCommand([Find(live, "Ornithopter").InstanceId]));
        var stacked = Save(live);
        var expected = await Finish(live, sent, prompt, "Ornithopter");
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var replay = await GameFacade.FromSnapshot(stacked, Position,
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound))
        {
            Assert.Equal(expected, await Finish(replay, replayPrompts, await Latest(replayPrompts), "Ornithopter"));
        }
        await stop.CancelAsync();
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Permanent Find(GameFacade game, string name) => game.Seats
        .SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().Single(card => card.Name == name);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Latest(Channel<PromptDto> prompts)
    {
        var prompt = await Next(prompts);
        while (prompts.Reader.TryRead(out var next)) prompt = next;
        return prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, string name)
    {
        var target = Find(game, name);
        var placements = new List<CounterAddedEvent>();
        game.Game.Services.EventBus.Subscribe<CounterAddedEvent>(placement => placements.Add(placement));
        Assert.Equal(1, game.LiveStack.Count);
        while (game.LiveStack.Count > 0)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        Assert.Equal(1, target.Counters.Count(CounterType.Charge));
        var placed = Assert.Single(placements);
        Assert.Same(target, placed.Target);
        Assert.Equal(1, placed.Amount);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
