using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OwnEntryCountersReplayTests
{
    private const int Seed = 61412;
    private const string Name = "Ivy Elemental";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavedXChoiceReplaysAndOnlyTheArrivedCardShowsCounters(int seats)
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var card = Assert.Single(live.Alice.Zones.Hand.CardsView, c => c.Name == Name);
        var hand = live.GetStateFor(live.Alice.Id)!.Players.Single(p => p.Id == live.Alice.Id).Hand.Cards.Single(c => c.Name == Name);
        Assert.Empty(hand.Counters!);

        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var ask = await Answer(live, prompts, prompt, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseXCommand), ask.ExpectedKinds);
        Assert.Equal(2, ask.MaxX);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        await Resolve(live, prompts, ask, 2);
        foreach (var x in new[] { 2, 0 })
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var remembered = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) remembered = later;
            await Resolve(replay, replayPrompts, remembered, x);
            Assert.Same(card, Assert.Single(live.Alice.Zones.Battlefield.CardsView, c => c.Name == Name));
        }

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var mine = new Seat(Hand: [Name], Battlefield: ["Forest", "Forest", "Forest"]);
            return (seats == 2 ? LiveTable.Create(mine, new Seat())
                : LiveTable.Create(mine, new Seat(), new Seat(), new Seat())).Facade;
        }
    }

    private static async Task Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto ask, int x)
    {
        var prompt = await Answer(game, prompts, ask, new ChooseXCommand(x));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(game, prompts, prompt, new ChooseManaCommand([]));
        var stack = Assert.Single(game.GetStateFor(game.Alice.Id)!.Stack);
        Assert.Equal(Name, stack.Card!.Name);
        Assert.Empty(stack.Card.Counters!);
        var arrivals = new List<int>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { Name: Name } permanent)
                arrivals.Add(permanent.Counters.Count(CounterType.PlusOnePlusOne));
        });
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        Assert.Equal(x, Assert.Single(arrivals));
        if (x == 0)
            Assert.Contains(game.Alice.Zones.Graveyard.CardsView, card => card.Name == Name);
        else
        {
            var board = game.GetStateFor(game.Alice.Id)!.Players.Single(p => p.Id == game.Alice.Id).Battlefield.Cards;
            var permanent = Assert.Single(board, card => card.Name == Name);
            Assert.Equal(x, permanent.Toughness);
            Assert.Equal(x, permanent.Counters!["+1/+1"]);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
