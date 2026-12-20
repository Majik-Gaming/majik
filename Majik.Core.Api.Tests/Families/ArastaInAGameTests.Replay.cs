using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ArastaInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayingAnOpposingCastOrItsStackedFiringCreatesTheSameSpiderOnce(bool stacked)
    {
        const int seed = 349029657;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Bob.Zones.Hand.CardsView.Single(card => card.Name == Instant);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var pending = await Next(prompts);
        while (!pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            var command = pending.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : pending.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }
        pending.PlayerId.Should().Be(live.Bob.Id);
        if (stacked) pending = await FinishCast(live, prompts, pending);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        restored.PlayerId.Should().Be(pending.PlayerId);
        restored.ExpectedKinds.Should().Equal(pending.ExpectedKinds);
        (await Finish(replay, repeated, restored)).Should().Be(await Finish(live, prompts, pending));

        async Task<(Guid Token, string Board)> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            Spiders(facade.Alice).Should().BeEmpty();
            if (!stacked) prompt = await FinishCast(facade, queue, prompt);
            var trigger = Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
            trigger.Controller.Should().BeSameAs(facade.Alice);
            trigger.TargetRequests.Should().BeEmpty();
            while (facade.LiveStack.Count > 0) prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            var spider = Spiders(facade.Alice).Should().ContainSingle().Which;
            AssertSpider(spider, facade.Alice);
            facade.Bob.LifeTotal.Should().Be(17);
            return (spider.InstanceId, StateFingerprint.Of(facade.Seats, facade.LiveStack,
                facade.Triggers.PendingCount, includeStackIdentity: true));
        }
    }

    private static GameFacade Position() =>
        LiveTable.Create(new Seat(Battlefield: [Arasta]), new Seat(Hand: [Instant], Battlefield: ["Mountain"])).Facade;

    private static async Task<PromptDto> FinishCast(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
    {
        prompt = await Answer(facade, queue, prompt, new ChooseTargetsCommand([facade.Bob.Id]));
        while (facade.LiveStack.Top is not TriggeredAbility)
        {
            var command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(facade, prompt);
            prompt = await Answer(facade, queue, prompt, command);
        }
        return prompt;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}