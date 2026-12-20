using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CarnelianOrbReplayTests
{
    private const int Seed = 348773548;

    [Fact]
    public async Task TheFourthSeatReplaysThePaidHasteFromManaInItsPoolAndFromTheStack()
    {
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [CarnelianOrbInAGameTests.Dragon], Battlefield: [CarnelianOrbInAGameTests.Orb])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var caster = live.Seats[3];
        var orb = Assert.Single(caster.Zones.Battlefield.CardsView, card => card.Name == CarnelianOrbInAGameTests.Orb);
        var dragon = Assert.Single(caster.Zones.Hand.CardsView, card => card.Name == CarnelianOrbInAGameTests.Dragon);
        var priority = await Next(prompts);
        while (priority.PlayerId != caster.Id || live.CurrentPhase != StepStateType.PreCombatMain
            || !priority.ExpectedKinds.Contains(nameof(ActivateManaAbilityCommand)))
            priority = await Answer(live, prompts, priority, SnapshotReplayTests.NextCommand(live, priority));

        priority = await Answer(live, prompts, priority, new ActivateManaAbilityCommand(orb.InstanceId, "R"));
        Assert.NotNull(Assert.Single(caster.ManaPool.Units).Rider);
        var paidNext = Snapshot(live);
        priority = await Answer(live, prompts, priority, LiveTable.Cast(dragon));
        Assert.Equal(1, live.LiveStack.Count);
        AssertStackHaste(live);
        var stacked = Snapshot(live);
        var result = await Resolve(live, prompts, priority);

        foreach (var snapshot in new[] { paidNext, stacked })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (snapshot == paidNext)
            {
                Assert.NotNull(Assert.Single(replay.Seats[3].ManaPool.Units).Rider);
                var hand = Assert.Single(replay.Seats[3].Zones.Hand.CardsView, card => card.Name == CarnelianOrbInAGameTests.Dragon);
                restored = await Answer(replay, replayPrompts, restored, LiveTable.Cast(hand));
            }
            Assert.Equal(1, replay.LiveStack.Count);
            AssertStackHaste(replay);
            Assert.Equal(result, await Resolve(replay, replayPrompts, restored));
        }
    }

    private static void AssertStackHaste(GameFacade game)
    {
        var spell = Assert.Single(game.LiveStack.GetAll());
        foreach (var seat in game.Seats)
            Assert.Contains("Haste", StateSnapshotter.SnapshotStackObjectCore(spell, seat).Card!.Keywords!);
    }

    private static GameSnapshot Snapshot(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto priority)
    {
        while (!game.LiveStack.IsEmpty)
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());

        var dragon = Assert.Single(game.Seats[3].Zones.Battlefield.CardsView.OfType<Permanent>(),
            card => card.Name == CarnelianOrbInAGameTests.Dragon);
        Assert.True(dragon.HasEffectiveKeyword("Haste"));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand action)
    {
        await game.SubmitAsync(action with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
