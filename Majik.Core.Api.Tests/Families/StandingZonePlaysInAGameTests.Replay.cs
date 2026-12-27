using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StandingZonePlaysInAGameTests
{
    [Fact]
    public async Task APrivateTopCastCanResumeAtThePaymentPromptAfterReplay()
    {
        const int seed = 331;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var listen = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        var current = await Next(prompts);
        while (current.PlayerId != live.Alice.Id || current.LegalActions is not { CastableCardIds.Count: > 0 } offers
            || !offers.CastableCardIds.Contains(live.Alice.Zones.Library.CardsView[0].InstanceId))
            current = await Answer(live, prompts, current, SnapshotReplayTests.NextCommand(live, current));

        var card = live.Alice.Zones.Library.CardsView[0];
        current = await Answer(live, prompts, current, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseManaCommand), current.ExpectedKinds);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var saved = Fingerprint(live);

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(current.PlayerId, restored.PlayerId);
        Assert.Equal(current.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(saved, Fingerprint(replay));
        Assert.Equal(await Finish(live, prompts, current), await Finish(replay, replayPrompts, restored));

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
        {
            prompt = await Answer(game, queue, prompt, new ChooseManaCommand([]));
            while (game.LiveStack.Count > 0)
                prompt = await Answer(game, queue, prompt, new PassPriorityCommand());
            Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Llanowar Elves");
            return Fingerprint(game);
        }

        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Augur, "Ornithopter", "Memnite", "Forest"], Wastes: 0,
                Library: Enumerable.Repeat("Llanowar Elves", 12).ToArray()), new Seat()).Facade;

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static Task<PromptDto> Next(Channel<PromptDto> queue) =>
            queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
    }
}
