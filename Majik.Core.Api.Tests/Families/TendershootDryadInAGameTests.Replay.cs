using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TendershootDryadInAGameTests
{
    [Fact]
    public async Task FourSeatReplayCrossesTheTenthPermanentAtTheSameFiring()
    {
        const int seed = 702131;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));

        var source = ReplayFiring(live);
        var before = Save(live);
        await Finish(live, prompts, prompt);
        var after = Save(live);
        var expected = Fingerprint(live);

        foreach (var (snapshot, unresolved) in new[] { (before, true), (after, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, ReplayPosition,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (unresolved) Assert.Equal(source, ReplayFiring(replay));
            await Finish(replay, replayPrompts, restored);
            Assert.Equal(expected, Fingerprint(replay));
        }
    }

    private static GameFacade ReplayPosition() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
        new Seat(Battlefield: [Dryad, .. Enumerable.Repeat("Forest", 8)])).Facade;

    private static ObjectRef ReplayFiring(GameFacade facade)
    {
        var firing = Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
        var program = Assert.IsType<TriggerProgram.FrameProgram>(firing.Program);
        Assert.IsType<TriggerDef.EachUpkeep>(program.Frame.When);
        Assert.Same(facade.Seats[3], firing.ControllerWhenTriggered);
        Assert.False(facade.Seats[3].HasCitysBlessing);
        return Assert.IsAssignableFrom<Permanent>(firing.Source).Ref;
    }

    private static async Task Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!facade.LiveStack.IsEmpty)
            prompt = await Answer(facade, prompts, prompt, new PassPriorityCommand());
        Assert.True(facade.Seats[3].HasCitysBlessing);
        CheckTokens(facade.Seats[3], 1, blessed: true);
        facade.Seats.Take(3).Should().OnlyContain(p => !p.HasCitysBlessing);
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

    private static GameSnapshot Save(GameFacade facade) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
