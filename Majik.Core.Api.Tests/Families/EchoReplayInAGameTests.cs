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

public sealed class EchoReplayInAGameTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(2)]
    public async Task AnOpenEchoOfferRestoresWithTheSamePayerAndPrice(int leavingSeat)
    {
        const int seed = 70230;
        static GameFacade Setup() => LiveTable.Create(
            new Seat(Battlefield: ["Mogg War Marshal", "Mountain", "Mountain"]), new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Setup();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var waiting = await Next(livePrompts);
        while (waiting.YesNoView is null)
        {
            await live.SubmitAsync(SnapshotReplayTests.NextCommand(live, waiting) with { PlayerId = waiting.PlayerId });
            waiting = await Next(livePrompts);
        }
        Assert.Contains("sacrifice Mogg War Marshal", waiting.YesNoView.Question);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Setup,
            facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(waiting.YesNoView.Question, restored.YesNoView?.Question);
        Assert.Equal(waiting.PlayerId, restored.PlayerId);
        if (leavingSeat >= 0)
        {
            await live.ConcedeAsync(live.Seats[leavingSeat].Id).WaitAsync(HangGuard.Bound);
            await replay.ConcedeAsync(replay.Seats[leavingSeat].Id).WaitAsync(HangGuard.Bound);
            Assert.True(replay.Seats[leavingSeat].HasLost);
            if (leavingSeat == 0)
            {
                Assert.False(replay.RemoteAgentOf(restored.PlayerId).HasPending);
                Assert.Empty(replay.Alice.Zones.Battlefield.CardsView);
                Assert.Equal(Fingerprint(live), Fingerprint(replay));
                return;
            }
        }
        await live.SubmitAsync(new ChooseYesNoCommand(false) { PlayerId = waiting.PlayerId });
        await replay.SubmitAsync(new ChooseYesNoCommand(false) { PlayerId = restored.PlayerId });
        await AfterOffer(livePrompts);
        await AfterOffer(replayPrompts);
        Assert.Contains(replay.Alice.Zones.Graveyard.CardsView, card => card.Name == "Mogg War Marshal");
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task AfterOffer(Channel<PromptDto> prompts)
    {
        while ((await Next(prompts)).YesNoView is not null) { }
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
}
