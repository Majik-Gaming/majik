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

public sealed class TriggeredLineReplayTests
{
    private const int Seed = 6296;

    // CR 603.3a-d. The fourth seat orders its two triggers and chooses their targets before priority.
    // Restart at each kind of question, including the second target with the first trigger already stacked.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task FourSeats_SaveDuringAnnouncement_ReplaysTheSameQuestionAndResult(int checkpoint)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 2, rng: new GameRandom(Seed));

        var question = await Next(prompts);
        while (!question.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
            question = await Answer(live, prompts, question, SnapshotReplayTests.NextCommand(live, question));
        var order = question.TriggerOptions!.Reverse().Select(o => o.SourceInstanceId).ToArray();
        for (var i = 0; i < checkpoint; i++)
            question = await Announce(live, prompts, question, i);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, question, checkpoint, order);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.PlayerId, restored.PlayerId);
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(question.TriggerOptions?.Select(o => o.TriggerId), restored.TriggerOptions?.Select(o => o.TriggerId));
        Assert.Equal(question.Candidates?.Select(c => c.InstanceId), restored.Candidates?.Select(c => c.InstanceId));
        Assert.Equal(expected, await Finish(replay, repeated, restored, checkpoint, order));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat(Battlefield: ["Eidolon of Inspiration", "Luminarch Aspirant", "Grizzly Bears"])).Facade;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static Creature Bears(GameFacade game) =>
        (Creature)game.Seats[3].Zones.Battlefield.CardsView.Single(c => c.Name == "Grizzly Bears");

    private static Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto question, int index)
    {
        Assert.Equal(game.Seats[3].Id, question.PlayerId);
        Assert.Equal(2, Bears(game).GetEffectivePower());
        if (index == 0)
        {
            Assert.Contains(nameof(OrderTriggersCommand), question.ExpectedKinds);
            Assert.Equal(2, question.TriggerOptions!.Count);
            return Answer(game, prompts, question, new OrderTriggersCommand(
                question.TriggerOptions.Select(o => o.TriggerId).Reverse().ToArray()));
        }
        Assert.Equal(index - 1, game.LiveStack.Count);
        Assert.Contains(nameof(ChooseTargetsCommand), question.ExpectedKinds);
        Assert.DoesNotContain(nameof(CancelCastCommand), question.ExpectedKinds);
        Assert.Equal((1, 1), (question.TargetsView!.MinTargets, question.TargetsView.MaxTargets));
        Assert.Equal(game.Seats[3].Zones.Battlefield.CardsView.Select(c => c.InstanceId).Order(),
            question.Candidates!.Select(c => c.InstanceId).Order());
        return Answer(game, prompts, question, new ChooseTargetsCommand([Bears(game).InstanceId]));
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto question,
        int index, Guid?[] order)
    {
        for (; index <= 2; index++) question = await Announce(game, prompts, question, index);
        Assert.Equal(2, game.LiveStack.Count);
        Assert.Equal(order, game.LiveStack.GetAll().Cast<TriggeredAbility>().Select(a => (Guid?)((ICard)a.Source).InstanceId));
        foreach (var entry in game.LiveStack.GetAll())
        {
            var ability = Assert.IsType<TriggeredAbility>(entry);
            Assert.Same(game.Seats[3], ability.Controller);
            Assert.Same(Bears(game), Assert.Single(Assert.Single(ability.ChosenTargets)));
        }
        while (game.LiveStack.Count != 0)
            question = await Answer(game, prompts, question, new PassPriorityCommand());
        Assert.Equal((5, 3), (Bears(game).GetEffectivePower(), Bears(game).GetEffectiveToughness()));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
    }
}
