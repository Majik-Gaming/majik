using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlanetKillerInAGameTests
{
    [Fact]
    public async Task SavedStackReplaysTheNamedSeatAndCounterPlacement()
    {
        const int seed = 81;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attacker = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Name);
        var offer = await Next(livePrompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == attacker.InstanceId) == true
                ? new DeclareAttackersCommand([new(attacker.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, livePrompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Same(live.Bob, firing.TriggeringPlayer);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        var replayed = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(firing.SourceObject, replayed.SourceObject);
        Assert.Equal(firing.Id, replayed.Id);
        Assert.Same(replay.Bob, replayed.TriggeringPlayer);

        Assert.Equal(await Finish(live, livePrompts, offer), await Finish(replay, replayPrompts, restored));

        static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [Name]),
            new Seat(Battlefield: ["Forest", "Forest"])).Facade;
        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto offer, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
        static async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto offer)
        {
            while (game.CurrentPhase == StepStateType.CombatDamage)
                offer = await Answer(game, queue, offer, new PassPriorityCommand());
            var planet = Assert.IsAssignableFrom<Permanent>(
                game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Name));
            Assert.Equal(2, planet.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(11, game.Bob.LifeTotal);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }
}
