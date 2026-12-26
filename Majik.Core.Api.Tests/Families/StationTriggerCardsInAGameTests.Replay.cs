using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationTriggerCardsInAGameTests
{
    [Fact]
    public async Task AStackedStationTriggerSurvivesSaveAndReplay()
    {
        const int seed = 722;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var stone = Assert.Single(live.Alice.Zones.Hand.CardsView);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(stone.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(stone));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        Assert.IsType<TriggeredAbility>(live.LiveStack.Top);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => restored.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var resumed = await Next(restored);
        while (restored.Reader.TryRead(out var later)) resumed = later;
        Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(await Finish(live, prompts, prompt), await Finish(replay, restored, resumed));

        static GameFacade Position()
        {
            var table = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
                [new Seat(Hand: ["Mind Stone"], Battlefield: ["Wastes", Vessel]), new Seat(), new Seat(), new Seat()]);
            using var scope = table.Facade.Game.EnterScope();
            Charge(table.Facade.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == Vessel), 7);
            return table.Facade;
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto at, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = at.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto at)
        {
            while (facade.LiveStack.Count > 0) at = await Answer(facade, queue, at, new PassPriorityCommand());
            Assert.Single(Borgs(facade.Alice));
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
