using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonEggInAGameTests
{
    // A saved game replays the creation and the activation to the same board (CR 111.3).
    [Fact]
    public async Task ASavedGameReplaysTheTokensCreationAndActivation()
    {
        const int seed = 350769385;
        static GameFacade Table() => LiveTable.Create(
            new Seat(Hand: ["Shock"], Battlefield: [Egg, "Mountain", "Mountain"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var shock = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Shock");
        var egg = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Egg);
        var question = await Next(prompts);
        while (!Dragons(live.Alice).Any())
        {
            var command = question.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true ? LiveTable.Cast(shock)
                : question.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([egg.InstanceId])
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            question = await Answer(live, prompts, question, command);
        }
        var token = Assert.Single(Dragons(live.Alice));
        question = await Answer(live, prompts, question,
            new ActivateAbilityCommand(token.InstanceId, Pump(token).Id));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(await Finish(live, prompts, question), await Finish(replay, repeated, restored));

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
        {
            while (!game.LiveStack.IsEmpty || Dragons(game.Alice).Single().GetEffectivePower() == 2)
                prompt = await Answer(game, queue, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([]) : new PassPriorityCommand());
            Assert.Equal((3, 2), Stats(Dragons(game.Alice).Single()));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
