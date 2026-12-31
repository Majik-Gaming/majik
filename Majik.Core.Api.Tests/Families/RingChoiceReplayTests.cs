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

public sealed class RingChoiceReplayTests
{
    private const int Seed = 193;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayAtTheChoiceLetsEachGameNameItsOwnBearer(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var liveWatching = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));

        var original = await Next(livePrompts);
        for (var step = 0; step < 48 && original.Label != "Choose your Ring-bearer"; step++)
        {
            await live.SubmitAsync(SnapshotReplayTests.NextCommand(live, original) with { PlayerId = original.PlayerId });
            original = await Next(livePrompts);
        }

        Assert.Equal("Choose your Ring-bearer", original.Label);
        Assert.Equal(live.Seats[0].Id, original.PlayerId);
        Assert.NotNull(original.ChoiceView);
        Assert.Equal(1, original.ChoiceView.Min);
        Assert.Equal(1, original.ChoiceView.Max);
        var choices = Assert.IsAssignableFrom<IReadOnlyList<CardSnapshotDto>>(original.Candidates);
        Assert.Equal(new[] { "Grizzly Bears", "Runeclaw Bear" }, choices.Select(card => card.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, live.Seats[0].Ring?.TemptCount);
        Assert.Null(live.Seats[0].Ring?.RingBearer);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(p => forkPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(forkPrompts);
        while (forkPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(original.Label, restored.Label);
        Assert.Equal(original.ChoiceView, restored.ChoiceView);
        Assert.Equal(choices.Select(card => card.InstanceId), restored.Candidates!.Select(card => card.InstanceId));

        await Choose(fork, forkPrompts, restored, choices[1].InstanceId);
        Assert.Null(live.Seats[0].Ring?.RingBearer);
        await Choose(live, livePrompts, original, choices[0].InstanceId);

        GameFacade Position()
        {
            var chooser = new Seat(Battlefield: ["Call of the Ring", "Grizzly Bears", "Runeclaw Bear"]);
            var opponent = new Seat(Battlefield: ["Runeclaw Bear"]);
            return (seats == 2 ? LiveTable.Create(chooser, opponent)
                : LiveTable.Create(chooser, opponent, new Seat(), new Seat())).Facade;
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task Choose(GameFacade game, Channel<PromptDto> prompts, PromptDto question, Guid chosen)
    {
        await game.SubmitAsync(new ChoiceCommand(question.ChoiceView!.Kind, [chosen]) { PlayerId = question.PlayerId })
            .WaitAsync(HangGuard.Bound);
        await Next(prompts);
        Assert.Equal(chosen, game.Seats[0].Ring?.RingBearer?.InstanceId);
        Assert.Equal(1, game.Seats[0].Ring?.TemptCount);
    }
}
