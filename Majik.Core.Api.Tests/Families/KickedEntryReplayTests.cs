using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Random;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class KickedEntryReplayTests
{
    private const int Seed = 3529;
    private const string Source = "Citanul Woodreaders";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWaitingKickedTriggerSurvivesSaveAndReplay(int seats)
    {
        var mine = new Seat(Hand: [Source], Battlefield: Enumerable.Repeat("Forest", 6).ToArray());
        GameFacade Position() => (seats == 2 ? LiveTable.Create(mine, new Seat())
            : LiveTable.Create(mine, new Seat(), new Seat(), new Seat())).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var source = live.Seats[0].Zones.Hand.GetCards().Single(card => card.Name == Source);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var ready = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var kicked = ready.LegalActions?.CastOptions?.FirstOrDefault(option =>
                option.CardInstanceId == source.InstanceId && option.Kind == "Kicked");
            GameCommand action = kicked is null
                ? ready.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(live, ready)
                : new CastSpellCommand(source.InstanceId, [], null, null, kicked.Id);
            ready = await Answer(live, prompts, ready, action);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var hand = live.Seats[0].Zones.Hand.GetCards().Count();
        var expected = await Finish(live, prompts, ready);
        Assert.Equal(hand + 2, live.Seats[0].Zones.Hand.GetCards().Count());

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var replayReady = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) replayReady = later;
        Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(expected, await Finish(replay, replayPrompts, replayReady));
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto ready)
    {
        while (!game.LiveStack.IsEmpty) ready = await Answer(game, prompts, ready, new PassPriorityCommand());
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand action)
    {
        await game.SubmitAsync(action with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
