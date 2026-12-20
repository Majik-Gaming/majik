using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GadrakInAGameTests
{
    [Fact]
    public async Task ReplayingTheEndStepRecountsTheEarlierCreatureDeath()
    {
        const int seed = 349340490;
        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(
                new Seat(Battlefield: [Gadrak, "Mountain"], Hand: ["Lightning Bolt"]),
                new Seat(Battlefield: ["Grizzly Bears"])).Facade;
        }

        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var bolt = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == "Lightning Bolt");
        var bear = Assert.Single(live.Bob.Zones.Battlefield.CardsView, card => card.Name == "Grizzly Bears");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var prompt = await Next(prompts.Reader);
        while (live.CurrentPhase != StepStateType.End || live.LiveStack.Top is not TriggeredAbility)
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([bear.InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(bolt.InstanceId) == true
                    ? LiveTable.Cast(bolt)
                    : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts.Reader);
        }

        Assert.Equal(1, live.Game.Services.TurnState.NontokenCreaturesDiedThisTurn);
        var original = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        var replayed = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);

        Assert.Equal((original.Id, original.SourceObject), (replayed.Id, replayed.SourceObject));
        Assert.Equal(1, replay.Game.Services.TurnState.NontokenCreaturesDiedThisTurn);
        await Resolve(live, prompts.Reader, prompt);
        await Resolve(replay, replayPrompts.Reader, restored);
        Assert.Equal(1, Treasures(live.Alice));
        Assert.Equal(1, Treasures(replay.Alice));
    }

    private static async Task Resolve(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto prompt)
    {
        while (game.LiveStack.Count > 0)
        {
            var answer = SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }
    }

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
