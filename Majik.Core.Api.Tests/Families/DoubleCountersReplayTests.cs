using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DoubleCountersReplayTests
{
    [Fact]
    public async Task SavedTriggerAndItsForkRetainTheAnnouncedObject()
    {
        const int seed = 70110;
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
            while (live.LiveStack.Top is not TriggeredAbility)
            {
                var command = prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([Target(live).InstanceId])
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand([])
                        : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(draw.InstanceId) == true
                            ? LiveTable.Cast(draw) : SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }

            var trigger = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
            var original = Target(live);
            var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            Assert.True(fork.State.IsComplete);
            var copy = (Permanent)fork.State.CardMap[original.InstanceId];
            using (fork.Driver.Open())
            {
                fork.Game.Services.Effects.Register(ControlEffects.Gain(copy, fork.State.PlayerMap[live.Bob]));
                await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            }
            Assert.Equal(2, copy.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Same(trigger, live.LiveStack.Top);
            Assert.Equal(2, original.Counters.Count(CounterType.PlusOnePlusOne));

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var actual = await Finish(live, prompts.Reader, prompt);

            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var next = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) next = later;
            Assert.Equal(actual, await Finish(replay, replayPrompts.Reader, next));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static GameFacade Position()
        {
            var live = LiveTable.Create(
                new Seat(Hand: ["Divination"], Battlefield: ["Chief Miles O'Brien", "Grizzly Bears", "Island", "Island", "Island"]),
                new Seat()).Facade;
            CountersService.Add(Target(live), CounterType.PlusOnePlusOne, 2);
            return live;
        }

        static Permanent Target(GameFacade facade) =>
            Assert.Single(facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.Name == "Grizzly Bears");

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        static async Task<(string State, int Placements, int Amount)> Finish(GameFacade facade, ChannelReader<PromptDto> reader,
            PromptDto prompt)
        {
            var placements = new List<CounterAddedEvent>();
            facade.EventBus.Subscribe<CounterAddedEvent>(placements.Add);
            while (facade.LiveStack.Count != 0)
                prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            Assert.Equal(4, Target(facade).Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(2, Assert.Single(placements).Amount);
            return (StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount),
                placements.Count, placements[0].Amount);
        }
    }
}
