using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DrawReplacementInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFullMissReplaysItsRandomBottomAndAForkCanDrawInstead(int seats)
    {
        using var live = ReplayPosition(seats, reveal: true);
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = live.SubscribePrompts(next => livePrompts.Writer.TryWrite(next));
        var liveChoice = await OpenDrawThree(live, livePrompts, IsRevealChoice);
        Assert.Equal(live.Seats[1].Id, liveChoice.PlayerId);
        Assert.Equal(new[] { "Draw a card", "Reveal until a land", "Reveal until a nonland" },
            liveChoice.ModeOptions!.Select(option => option.Text));
        Assert.Null(liveChoice.LibraryView);
        var pending = Fingerprint(live);
        var before = live.Seats[1].Zones.Library.CardsView.Select(card => card.InstanceId).ToArray();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(forkPrompts);
        var forkChoice = await Current(forkPrompts);

        await Answer(fork, forkPrompts, forkChoice, new ChooseModeCommand(0));

        Assert.Equal(1, fork.Seats[1].CardsDrawnThisTurn);
        Assert.Equal(pending, Fingerprint(live));

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(replayPrompts);
        var replayChoice = await Current(replayPrompts);
        Assert.Equal(liveChoice.ModeOptions, replayChoice.ModeOptions);
        var liveReveals = Reveals(live);
        var replayReveals = Reveals(replay);

        var liveNext = await Answer(live, livePrompts, liveChoice, new ChooseModeCommand(2));
        var replayNext = await Answer(replay, replayPrompts, replayChoice, new ChooseModeCommand(2));

        Assert.Equal(liveNext.ModeOptions, replayNext.ModeOptions);
        Assert.Equal(before, liveReveals.Select(reveal => reveal.Id));
        Assert.Equal(liveReveals, replayReveals);
        Assert.False(before.SequenceEqual(live.Seats[1].Zones.Library.CardsView.Select(card => card.InstanceId)));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(live.Seats[1].Zones.Library.CardsView.Cast<Card>().Select(card => card.Ref),
            replay.Seats[1].Zones.Library.CardsView.Cast<Card>().Select(card => card.Ref));
        Assert.Equal(0, live.Seats[1].CardsDrawnThisTurn);

        Task<GameFacade> Restore(Channel<PromptDto> prompts) =>
            GameFacade.FromSnapshot(snapshot, () => ReplayPosition(seats, reveal: true),
                facade => facade.SubscribePrompts(next => prompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConcedingBeforeChoosingAKindRevealsNothing(int seats)
    {
        using var game = ReplayPosition(seats, reveal: true);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await OpenDrawThree(game, prompts, IsRevealChoice);
        var drawer = game.Seats[1];
        var reveals = Reveals(game);

        Assert.Equal(drawer.Id, offer.PlayerId);
        await game.ConcedeAsync(drawer.Id).WaitAsync(HangGuard.Bound);

        Assert.True(drawer.HasLost);
        Assert.Empty(reveals);
        Assert.Equal(0, drawer.CardsDrawnThisTurn);
        if (seats == 4) Assert.NotEqual(drawer.Id, (await Current(prompts)).PlayerId);
    }

    private static bool IsRevealChoice(PromptDto prompt) =>
        prompt.ModeOptions is { Count: 3 } options && options[0].Text == "Draw a card";

    private static List<(Guid Id, string Name)> Reveals(GameFacade game)
    {
        var reveals = new List<(Guid, string)>();
        game.EventBus.Subscribe<CardRevealedEvent>(reveal => reveals.Add((reveal.Card.InstanceId, reveal.Card.Name)));
        return reveals;
    }
}
