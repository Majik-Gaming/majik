using System.Text.Json;
using System.Threading.Channels;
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

public sealed partial class SkylineDespotInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFourSeatReplayKeepsTheCrownAndEachPrintedFiringBeforeAndAfterResolution(bool upkeep)
    {
        const int seed = 724603;
        using var liveIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position(upkeep);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        if (!upkeep)
        {
            var card = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == Despot);
            while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
                prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
            prompt = await Answer(live, prompts, prompt, LiveTable.Cast(card));
            Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
            prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        }

        while (live.LiveStack.Top is not TriggeredAbility)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        CheckFiring(live, firing, upkeep);
        var sourceObject = firing.SourceObject;
        Assert.Same(upkeep ? live.Alice : live.Seats[2], live.Game.Monarch);
        var before = Save(live);
        await Finish(live, prompts, prompt, upkeep);
        var after = Save(live);
        var expected = Fingerprint(live);

        foreach (var (snapshot, unresolved) in new[] { (before, true), (after, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(upkeep),
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (unresolved)
            {
                var restoredFiring = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
                CheckFiring(replay, restoredFiring, upkeep);
                Assert.Equal(sourceObject, restoredFiring.SourceObject);
                Assert.Same(upkeep ? replay.Alice : replay.Seats[2], replay.Game.Monarch);
            }
            await Finish(replay, replayPrompts, restored, upkeep);
            Assert.Equal(expected, Fingerprint(replay));
        }
    }

    private static GameFacade Position(bool upkeep)
    {
        var alice = upkeep
            ? new Seat(Battlefield: [Despot])
            : new Seat(Hand: [Despot], Battlefield: Enumerable.Repeat("Mountain", 7).ToArray());
        var facade = LiveTable.Create(alice, new Seat(), new Seat(), new Seat()).Facade;
        Assert.True(facade.Game.BecomeMonarch(upkeep ? facade.Alice : facade.Seats[2]));
        return facade;
    }

    private static void CheckFiring(GameFacade facade, TriggeredAbility firing, bool upkeep)
    {
        var program = Assert.IsType<TriggerProgram.FrameProgram>(firing.Program);
        if (upkeep)
        {
            Assert.IsType<ConditionDef.YouAreTheMonarch>(program.Frame.If);
            Assert.IsType<EffectDef.CreateCreatureTokens>(program.Frame.Effect);
        }
        else Assert.IsType<EffectDef.BecomeMonarch>(program.Frame.Effect);

        var source = Assert.IsAssignableFrom<Card>(firing.Source);
        Assert.Equal(Despot, source.Name);
        Assert.Equal(source.Ref, firing.SourceObject);
        Assert.Same(facade.Alice, firing.ControllerWhenTriggered);
        Assert.Empty(firing.TargetRequests);
        Assert.Null(firing.ModeRequest);
    }

    private static async Task Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt, bool upkeep)
    {
        while (!facade.LiveStack.IsEmpty)
            prompt = await Answer(facade, prompts, prompt, new PassPriorityCommand());
        Assert.Same(facade.Alice, facade.Game.Monarch);
        Dragons(facade.Alice, upkeep ? 1 : 0);
        foreach (var seat in facade.Seats.Skip(1)) Dragons(seat, 0);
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
