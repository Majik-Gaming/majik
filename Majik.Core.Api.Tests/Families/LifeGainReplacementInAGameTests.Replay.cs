using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeGainReplacementInAGameTests
{
    private const int ReplaySeed = 359237637;

    [Fact]
    public async Task AWaitingOrderCanBeSavedReplayedAndAnsweredDifferentlyInAnotherGame()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = ReplayPosition();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var spell = Assert.Single(live.Alice.Zones.Hand.CardsView);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(ReplaySeed));

        var waiting = await Next(livePrompts);
        for (var step = 0; !IsLifeChoice(waiting); step++)
        {
            Assert.True(step < 60);
            var command = waiting.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : waiting.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, waiting);
            await live.SubmitAsync(command with { PlayerId = waiting.PlayerId }).WaitAsync(HangGuard.Bound);
            waiting = await Next(livePrompts);
        }
        Assert.Equal(live.Alice.Id, waiting.PlayerId);

        var before = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var otherPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(replayPrompts);
        using var other = await Restore(otherPrompts);
        var replayChoice = await AtChoice(replayPrompts);
        var otherChoice = await AtChoice(otherPrompts);
        Assert.Equal(waiting.ModeOptions, replayChoice.ModeOptions);
        Assert.Equal(before, Fingerprint(replay));

        Assert.Equal(11, await Resolve(other, otherPrompts, otherChoice, 1));
        Assert.Equal(before, Fingerprint(live));
        Assert.Equal(12, await Resolve(live, livePrompts, waiting, 0));
        Assert.Equal(12, await Resolve(replay, replayPrompts, replayChoice, 0));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        async Task<GameFacade> Restore(Channel<PromptDto> prompts)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
            return await GameFacade.FromSnapshot(snapshot, ReplayPosition,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        }
    }

    private static GameFacade ReplayPosition() => LiveTable.Create(
        new Seat(Hand: ["Chaplain's Blessing"], Battlefield: ["Plains", "Boon Reflection", "Heron of Hope"]),
        new Seat(), new Seat(), new Seat()).Facade;

    private static async Task<PromptDto> AtChoice(Channel<PromptDto> prompts)
    {
        for (var step = 0; step < 60; step++)
        {
            var prompt = await Next(prompts);
            if (IsLifeChoice(prompt)) return prompt;
        }
        throw new InvalidOperationException("The game did not restore the gain order question.");
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static bool IsLifeChoice(PromptDto prompt) =>
        prompt.ModeOptions is not null
        && prompt.ModeOptions.Any(option => option.Text.StartsWith("Life gain — ", StringComparison.Ordinal));

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<int> Resolve(GameFacade facade, Channel<PromptDto> prompts, PromptDto choice, int answer)
    {
        var changes = new List<LifeChangedEvent>();
        facade.EventBus.Subscribe<LifeChangedEvent>(changes.Add);
        await facade.SubmitAsync(new ChooseModeCommand(answer) { PlayerId = choice.PlayerId }).WaitAsync(HangGuard.Bound);
        await Next(prompts);
        var change = Assert.Single(changes);
        Assert.Same(facade.Alice, change.Player);
        return change.NewLife - change.PreviousLife;
    }
}
