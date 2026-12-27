using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardExileCountInAGameTests
{
    [Fact]
    public async Task ForkAndReplayKeepTheAnnouncedPlayerAndExileIndependently()
    {
        const int seed = 112;
        static GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(Graveyard: ["Serra Angel"]),
                new Seat(Graveyard: ["Grizzly Bears", "Ornithopter", "Forest"])).Facade;
            StartingPosition.Put(facade, facade.Alice, ChapterSagaGame.Build(Chapter, facade.Alice), ZoneType.Battlefield);
            return facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var liveEvents = Watch(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var waiting = await Next(prompts);
        while (live.LiveStack.IsEmpty)
        {
            var command = waiting.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([live.Bob.Id])
                : SnapshotReplayTests.NextCommand(live, waiting);
            await live.SubmitAsync(command with { PlayerId = waiting.PlayerId }).WaitAsync(HangGuard.Bound);
            waiting = await Next(prompts);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var held = Fingerprint(live);
        var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            live.Game.Services.Stack, live.Game.Services.TurnState, live.Game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(3, fork.Game.PlayersAsSetUp[1].Zones.Exile.Count);
        Assert.Equal(live.Bob.LifeTotal - 2, fork.Game.PlayersAsSetUp[1].LifeTotal);

        var retargeted = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            live.Game.Services.Stack, live.Game.Services.TurnState, live.Game.Services.Cards);
        var forkAlice = retargeted.Game.PlayersAsSetUp[0];
        var forkBob = retargeted.Game.PlayersAsSetUp[1];
        using (retargeted.Driver.Open())
        {
            var aim = new TargetChange(retargeted.Game.Services.Stack.Top!, retargeted.Driver.ContextFor(forkAlice));
            Assert.True(aim.TryApply([forkAlice]));
            await retargeted.Driver.PriorityRoundAsync();
        }
        Assert.Equal(1, forkAlice.Zones.Exile.Count);
        Assert.Empty(forkBob.Zones.Exile.CardsView);
        Assert.Equal(live.Bob.LifeTotal - 1, forkBob.LifeTotal);
        Assert.Equal(held, Fingerprint(live));

        var expected = await Finish(live, prompts, waiting);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        List<string>? replayEvents = null;
        using var replay = await GameFacade.FromSnapshot(snapshot, Position, facade =>
        {
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
            replayEvents = Watch(facade);
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(waiting.PlayerId, restored.PlayerId);
        Assert.Equal(waiting.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(held, Fingerprint(replay));
        Assert.Equal(expected, await Finish(replay, replayPrompts, restored));
        Assert.Equal(liveEvents, replayEvents);

        static List<string> Watch(GameFacade facade)
        {
            var events = new List<string>();
            facade.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Exile) events.Add(move.Card.Name);
            });
            facade.EventBus.Subscribe<LifeChangedEvent>(loss => events.Add($"{loss.Player.Name} {loss.NewLife}"));
            return events;
        }

        static Task<PromptDto> Next(Channel<PromptDto> channel) =>
            channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

        static async Task<string> Finish(GameFacade facade, Channel<PromptDto> channel, PromptDto prompt)
        {
            while (!facade.LiveStack.IsEmpty)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(channel);
            }
            Assert.Equal(3, facade.Bob.Zones.Exile.Count);
            Assert.Equal(1, facade.Alice.Zones.Graveyard.CardsView.Count(card => card.Name == "Serra Angel"));
            return Fingerprint(facade);
        }
    }
}
