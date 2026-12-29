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
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    public async Task AnOpenEchoOfferRestoresWithTheSamePayerAndPrice(int leavingSeat, bool choosingMana)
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
        if (choosingMana)
        {
            await live.SubmitAsync(new ChooseYesNoCommand(true) { PlayerId = waiting.PlayerId });
            waiting = await Next(livePrompts);
            Assert.Equal("{1}{R}", waiting.ManaPayment?.TotalCost);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Setup,
            facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        AssertSameOffer(waiting, restored);
        if (leavingSeat >= 0)
        {
            var payer = waiting.PlayerId;
            var liveAfter = leavingSeat == 2 && choosingMana
                ? await ConcedeWithPaymentHeldAsync(live, leavingSeat, livePrompts.Reader)
                : await LiveTable.ConcedeAndReadPromptAsync(live, live.Seats[leavingSeat].Id, livePrompts.Reader);
            var replayAfter = await LiveTable.ConcedeAndReadPromptAsync(replay, replay.Seats[leavingSeat].Id, replayPrompts.Reader);
            Assert.True(replay.Seats[leavingSeat].HasLost);
            if (leavingSeat == 0)
            {
                Assert.False(replay.RemoteAgentOf(payer).HasPending);
                Assert.Empty(replay.Alice.Zones.Battlefield.CardsView);
                Assert.Equal(Fingerprint(live), Fingerprint(replay));
                return;
            }
            AssertSameOffer(waiting, liveAfter);
            AssertSameOffer(waiting, replayAfter);
            waiting = liveAfter;
            restored = replayAfter;
        }
        GameCommand answer = choosingMana ? new ChooseManaCommand([]) : new ChooseYesNoCommand(false);
        await live.SubmitAsync(answer with { PlayerId = waiting.PlayerId });
        await replay.SubmitAsync(answer with { PlayerId = restored.PlayerId });
        await AfterOffer(livePrompts);
        await AfterOffer(replayPrompts);
        var destination = choosingMana ? replay.Alice.Zones.Battlefield.CardsView : replay.Alice.Zones.Graveyard.CardsView;
        Assert.Contains(destination, card => card.Name == "Mogg War Marshal");
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    private static async Task<PromptDto> ConcedeWithPaymentHeldAsync(
        GameFacade game, int leavingSeat, ChannelReader<PromptDto> prompts)
    {
        var payer = game.RemoteAgentOf(game.Alice.Id);
        var leaving = game.Seats[leavingSeat];
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        payer.BeforePaymentPromptForTest = () =>
        {
            entered.TrySetResult();
            if (!release.Wait(HangGuard.Bound))
                throw new TimeoutException("The test did not release the replacement payment prompt.");
        };

        var next = LiveTable.ConcedeAndReadPromptAsync(game, leaving.Id, prompts);
        try
        {
            Assert.Same(entered.Task, await Task.WhenAny(entered.Task, next).WaitAsync(HangGuard.Bound));
            Assert.True(leaving.HasLost);
            Assert.True(game.RemoteAgentOf(leaving.Id).IsClosed);
            Assert.False(payer.HasPending);
            Assert.False(next.IsCompleted);
        }
        finally
        {
            payer.BeforePaymentPromptForTest = null;
            release.Set();
            await next;
        }
        return await next;
    }

    private static void AssertSameOffer(PromptDto expected, PromptDto actual)
    {
        Assert.Equal(expected.PlayerId, actual.PlayerId);
        Assert.Equal(expected.YesNoView?.Question, actual.YesNoView?.Question);
        Assert.Equal(expected.ManaPayment?.TotalCost, actual.ManaPayment?.TotalCost);
        Assert.Equal(expected.ManaPayment?.RemainingCost, actual.ManaPayment?.RemainingCost);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task AfterOffer(Channel<PromptDto> prompts)
    {
        while (await Next(prompts) is { YesNoView: not null } or { ManaPayment: not null }) { }
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
}
