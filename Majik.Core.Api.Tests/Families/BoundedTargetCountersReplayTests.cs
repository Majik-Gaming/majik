using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BoundedTargetCountersReplayTests
{
    [Fact]
    public async Task SavingTheChoiceAndForkingTheAnnouncedAbilityPreserveItsTargetSlot()
    {
        const int seed = 12206;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var draw = live.Alice.Zones.Hand.GetCards().Single(card => card.Name == "Divination");
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                var command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                    : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(draw.InstanceId) == true
                        ? LiveTable.Cast(draw) : SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var targets = Targets(live);
            prompt = await Answer(live, prompts.Reader, prompt, new ChooseTargetsCommand([.. targets.Select(t => t.InstanceId)]));
            Assert.IsType<TriggeredAbility>(live.LiveStack.Top);

            var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            Assert.True(fork.State.IsComplete);
            var ours = (Permanent)fork.State.CardMap[targets[0].InstanceId];
            var theirs = (Permanent)fork.State.CardMap[targets[1].InstanceId];
            using (fork.Driver.Open())
            {
                fork.Game.Services.Zones.MoveCard(theirs, ZoneType.Battlefield, ZoneType.Exile);
                await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            }
            Assert.Equal(1, ours.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, theirs.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.All(targets, target => Assert.Equal(0, target.Counters.Count(CounterType.PlusOnePlusOne)));
            var actual = await Finish(live, prompts.Reader, prompt);

            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var next = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) next = later;
            next = await Answer(replay, replayPrompts.Reader, next,
                new ChooseTargetsCommand([.. Targets(replay).Select(t => t.InstanceId)]));
            var restored = await Finish(replay, replayPrompts.Reader, next);
            Assert.Equal(actual.State, restored.State);
            Assert.Equal(actual.Placements, restored.Placements);
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: ["Divination"], Battlefield: ["Beverly Crusher, Ship's Doctor", "Grizzly Bears", "Island", "Island", "Island"]),
        new Seat(Battlefield: ["Hill Giant"])).Facade;

    private static Permanent[] Targets(GameFacade facade) =>
    [
        Assert.Single(facade.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == "Grizzly Bears"),
        Assert.Single(facade.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == "Hill Giant"),
    ];

    private static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
        reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Read(reader);
    }

    private static async Task<(string State, (Guid Target, int Amount)[] Placements)> Finish(
        GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
    {
        var placements = new List<CounterAddedEvent>();
        facade.EventBus.Subscribe<CounterAddedEvent>(placements.Add);
        while (facade.LiveStack.Count != 0)
            prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
        Assert.All(Targets(facade), target => Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne)));
        Assert.Equal(2, placements.Count);
        return (StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount),
            [.. placements.Select(placed => (placed.Target.InstanceId, placed.Amount))]);
    }
}
