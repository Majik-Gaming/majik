using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PutIntoLibraryInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkAndReplayKeepTheChosenCardsOwner(int seats)
    {
        const int seed = 360469989;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(next => livePrompts.Writer.TryWrite(next));
        var griptide = Assert.Single(live.Alice.Zones.Hand.CardsView);
        var foe = live.Seats.Last();
        var creature = Assert.Single(foe.Zones.Battlefield.CardsView);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var prompt = await Next(livePrompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            var command = prompt.LegalActions?.CastableCardIds.Contains(griptide.InstanceId) == true
                ? LiveTable.Cast(griptide) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, livePrompts, prompt, command);
        }
        Assert.Contains(prompt.Candidates!, candidate => candidate.InstanceId == creature.InstanceId);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var choose = new ChooseTargetsCommand([creature.InstanceId]);
        prompt = await Answer(live, livePrompts, prompt, choose);
        while (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(live, livePrompts, prompt, new ChooseManaCommand([]));
        Assert.False(live.LiveStack.IsEmpty);

        var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            live.LiveStack, live.Game.Services.TurnState, live.Game.Services.Cards);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(creature.InstanceId, fork.State.PlayerFor(foe).Zones.Library.CardsView[0].InstanceId);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var savedPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(next => savedPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var saved = await Next(savedPrompts);
        while (savedPrompts.Reader.TryRead(out var later)) saved = later;
        Assert.Contains(nameof(ChooseTargetsCommand), saved.ExpectedKinds);
        saved = await Answer(replay, savedPrompts, saved, choose);
        await Finish(live, livePrompts, prompt);
        await Finish(replay, savedPrompts, saved);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        GameFacade Position() => LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
            [new Seat(Hand: ["Griptide"], Battlefield: ["Island", "Island", "Island", "Island"]),
                .. Enumerable.Repeat(new Seat(), seats - 2), new Seat(Battlefield: ["Grizzly Bears"])]).Facade;

        async Task Finish(GameFacade game, Channel<PromptDto> queue, PromptDto pending)
        {
            while (!game.LiveStack.IsEmpty || pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            {
                var command = pending.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, pending);
                pending = await Answer(game, queue, pending, command);
            }
            var owner = game.Seats.Last();
            Assert.Equal(creature.InstanceId, owner.Zones.Library.CardsView[0].InstanceId);
            var theirLibrary = Assert.Single(game.GetStateFor(game.Alice.Id)!.Players, seat => seat.Id == owner.Id).Library;
            Assert.DoesNotContain(theirLibrary.Cards, card => card.InstanceId == creature.InstanceId);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
