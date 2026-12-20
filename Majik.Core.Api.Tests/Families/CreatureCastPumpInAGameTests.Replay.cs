using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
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

public sealed partial class CreatureCastPumpInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayingAChosenOrWaitingTriggerPumpsTheSameCreatureOnce(bool stacked)
    {
        const int seed = 349013584;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Myr);
        var target = Bear(live).InstanceId;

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
        pending.Candidates!.Select(card => card.InstanceId).Should().ContainSingle().Which.Should().Be(target);
        if (stacked) pending = await Answer(live, prompts, pending, new ChooseTargetsCommand([target]));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        restored.PlayerId.Should().Be(pending.PlayerId);
        restored.ExpectedKinds.Should().Equal(pending.ExpectedKinds);
        (restored.Candidates ?? []).Select(card => card.InstanceId)
            .Should().Equal((pending.Candidates ?? []).Select(card => card.InstanceId));

        (await Finish(replay, repeated, restored)).Should().Be(await Finish(live, prompts, pending));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var bear = Bear(facade);
            bear.InstanceId.Should().Be(target);
            Stats(bear).Should().Be((2, 2, false));
            if (!stacked) prompt = await Answer(facade, queue, prompt, new ChooseTargetsCommand([target]));
            var trigger = Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
            Assert.Same(bear, Assert.Single(Assert.Single(trigger.ChosenTargets)));
            while (facade.LiveStack.Count > 0) prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            Stats(bear).Should().Be((4, 4, true));
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static GameFacade Position() =>
        LiveTable.Create(new Seat(Hand: [Myr], Battlefield: [Monument, Bears, "Wastes", "Wastes", "Wastes"]),
            new Seat(Battlefield: [Bears])).Facade;

    private static Permanent Bear(GameFacade game) =>
        (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Bears);

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
