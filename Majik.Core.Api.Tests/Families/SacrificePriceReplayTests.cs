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

public sealed class SacrificePriceReplayTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task EchoRestoresTheSameLandPickerAndCommitsOnlyOnSubmit(int seats, bool cancel)
    {
        const int seed = 70230;
        GameFacade Setup()
        {
            var payer = new Seat(Battlefield: ["Skizzik Surger", "Forest", "Island", "Mountain", "Mind Stone"]);
            return (seats == 2 ? LiveTable.Create(payer, new Seat())
                : LiveTable.Create(payer, new Seat(), new Seat(), new Seat())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Setup();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var observing = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var offer = await Next(prompts);
        while (offer.YesNoView is null)
            offer = await Answer(live, prompts, offer, SnapshotReplayTests.NextCommand(live, offer));
        Assert.Contains("sacrifice two lands", offer.YesNoView.Question);
        var choose = await Answer(live, prompts, offer, new ChooseYesNoCommand(true));
        Assert.Equal(2, choose.ChoiceView?.Min);
        Assert.Equal(2, choose.ChoiceView?.Max);
        Assert.Equal(new[] { "Forest", "Island", "Mountain" }, choose.Candidates!.Select(card => card.Name).Order());

        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Setup,
            facade => facade.SubscribePrompts(p => restoredPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(restoredPrompts);
        while (restoredPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(choose.PlayerId, restored.PlayerId);
        Assert.Equal(choose.ChoiceView, restored.ChoiceView);
        Assert.Equal(choose.Candidates!.Select(card => card.InstanceId), restored.Candidates!.Select(card => card.InstanceId));

        GameCommand decision = cancel ? new CancelCastCommand() : new ChoiceCommand(choose.ChoiceView!.Kind,
            [.. choose.Candidates!.Where(card => card.Name != "Mountain").Select(card => card.InstanceId)]);
        await Answer(replay, restoredPrompts, restored, decision);
        Assert.Empty(live.Alice.Zones.Graveyard.CardsView);
        await Answer(live, prompts, choose, decision);
        Assert.Equal(cancel ? new[] { "Skizzik Surger" } : ["Forest", "Island"],
            live.Alice.Zones.Graveyard.CardsView.Select(card => card.Name).Order());
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
