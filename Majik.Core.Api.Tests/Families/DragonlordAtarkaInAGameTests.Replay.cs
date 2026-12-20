using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonlordAtarkaInAGameTests
{
    [Fact]
    public async Task AFourSeatGameReplaysBeforeAndAfterDividingBetweenAllThreeOpponents()
    {
        const int seed = 3493;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var card = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == Atarka);
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
        prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        while (prompt.TargetsView is null)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        Assert.Equal(live.Alice.Id, prompt.PlayerId);
        Assert.Equal(0, prompt.TargetsView.MinTargets);
        Assert.Equal(5, prompt.TargetsView.MaxTargets);
        var all = live.Seats.Skip(1).SelectMany(p => p.Zones.Battlefield.CardsView.Where(c => c.Name == Dreadmaw))
            .Select(c => c.InstanceId).ToArray();
        Assert.Equal(6, all.Length);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            live.SubmitAsync(new ChooseTargetsCommand(all) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound));
        prompt = await Answer(live, prompts, prompt, new ChooseTargetsCommand(Recipients(live).Select(c => c.InstanceId).ToArray()));
        var pending = Save(live);
        prompt = await Divide(live, prompts, prompt);
        var stacked = Save(live);
        var expected = await Finish(live, prompts, prompt);

        foreach (var (snapshot, needsDivision) in new[] { (pending, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (needsDivision) restored = await Divide(replay, replayPrompts, restored);
            Assert.Equal(expected, await Finish(replay, replayPrompts, restored));
        }

        static GameFacade Position()
        {
            var opponents = new Seat(Battlefield: [Dreadmaw, Dreadmaw]);
            return LiveTable.Create(new Seat(Hand: [Atarka], Battlefield: ["Forest", .. Enumerable.Repeat("Mountain", 6)]),
                opponents, opponents, opponents).Facade;
        }
    }

    private static Permanent[] Recipients(GameFacade facade) => facade.Seats.Skip(1)
        .Select(seat => (Permanent)seat.Zones.Battlefield.CardsView.First(c => c.Name == Dreadmaw)).ToArray();

    private static async Task<PromptDto> Divide(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var division = Assert.IsType<DamageDivisionViewDto>(prompt.DamageDivisionView);
        var cards = Recipients(facade);
        Assert.Equal(facade.Alice.Id, prompt.PlayerId);
        Assert.Equal(5, division.TotalDamage);
        Assert.Equal(cards.Select(c => c.InstanceId), division.Targets.Select(t => t.TargetId));
        return await Answer(facade, prompts, prompt,
            new ChooseDamageDivisionCommand([new(cards[0].InstanceId, 1), new(cards[1].InstanceId, 1), new(cards[2].InstanceId, 3)]));
    }

    private static async Task<string> Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var firing = Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
        Assert.Equal(new[] { 1, 1, 3 }, firing.ChosenDamageDivision!.Select(share => share.Amount));
        var card = Assert.IsAssignableFrom<Card>(firing.Source);
        Assert.Equal(card.Ref, firing.SourceObject);
        while (!facade.LiveStack.IsEmpty)
            prompt = await Answer(facade, prompts, prompt, new PassPriorityCommand());
        Assert.Equal(new[] { 1, 1, 3 }, Recipients(facade).Select(c => c.MarkedDamage));
        return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }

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
