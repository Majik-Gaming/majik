using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class DecisionCorrectionTests
{
    private const int Seed = 5584;

    [Fact]
    public async Task ARefusedNumberReplaysTheReviewAndOnlyTheLegalEditCompletesIt()
    {
        var answers = new List<int>();
        using var facade = Position(answers);
        var review = await ReachReview(facade);
        var saved = facade.SaveSnapshot();
        var remote = facade.RemoteAgentOf(review.PlayerId);
        var payload = remote.PendingPayload;
        var repeatedPrompts = 0;
        remote.PromptRequested += _ => repeatedPrompts++;
        for (var i = 0; i < 1000; i++)
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(facade, review, new ChooseXCommand(5)));
        repeatedPrompts.Should().Be(0);
        remote.PendingPayload.Should().BeSameAs(payload);
        facade.Log.Count.Should().Be(saved.Log.Count);
        answers.Should().BeEmpty();

        var replayedAnswers = new List<int>();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(facade.SaveSnapshot(), () => Position(replayedAnswers),
            onFacadeCreated: f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredReview = await ReadReview(prompts.Reader);
        restoredReview.PlayerId.Should().Be(restored.Alice.Id);
        (restoredReview.MinX, restoredReview.MaxX).Should().Be((1, 4));
        restoredReview.Notice.Should().Be(review.Notice).And.Contain("more than 4").And.Contain("1");
        replayedAnswers.Should().BeEmpty();
        await Submit(restored, restoredReview, new ChooseXCommand(3));
        await Submit(facade, review, new ChooseXCommand(3));
        replayedAnswers.Should().Equal(3);
        answers.Should().Equal(3);
        restored.Log.Count.Should().Be(saved.Log.Count + 1);

        var finalAnswers = new List<int>();
        using var completed = await GameFacade.FromSnapshot(restored.SaveSnapshot(), () => Position(finalAnswers))
            .WaitAsync(HangGuard.Bound);
        finalAnswers.Should().Equal(3);
        completed.Log.Count.Should().Be(restored.Log.Count);
    }

    [Fact]
    public async Task AHostCloseThatAnswersAnOpenCorrectionIsReplayedAsADeparture()
    {
        var answers = new List<int>();
        using var facade = Position(answers);
        var review = await ReachReview(facade);
        var entries = new List<DecisionLogEntry>();
        facade.Game.Services.Decisions.Decided += entries.Add;
        // ConcedeAsync waits for the departure. The engine still has to pick
        // up the closed answer before publishing the next stable snapshot.
        var next = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sub = facade.SubscribePrompts(p => next.TrySetResult(p.PlayerId));
        await facade.ConcedeAsync(review.PlayerId).WaitAsync(HangGuard.Bound);
        var survivor = await next.Task.WaitAsync(HangGuard.Bound);
        survivor.Should().NotBe(review.PlayerId);

        entries.Where(e => e.Decision is ChooseNumber).Should().ContainSingle()
            .Which.Origin.Should().Be(AnswerOrigin.FallbackSeatClosed);
        answers.Should().Equal(1);
        var saved = facade.SaveSnapshot();
        var marker = saved.Log.Select(entry => entry.Command).OfType<LoggedDeparture>().Should().ContainSingle().Which;
        marker.Input.Point.Phase.Should().Be(DeparturePhase.Correction);
        var replayed = new List<int>();
        var seen = new List<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(saved, () => Position(replayed),
            onFacadeCreated: f => f.SubscribePrompts(seen.Add)).WaitAsync(HangGuard.Bound);
        restored.Alice.HasLost.Should().BeTrue();
        seen.Should().NotContain(p => p.MinX == 1);
        var seat = facade.Seats.ToList().FindIndex(p => p.Id == survivor);
        seen.Last().PlayerId.Should().Be(restored.Seats[seat].Id);
        replayed.Should().Equal(answers);
        restored.Log.Count.Should().Be(saved.Log.Count);
    }

    private static GameFacade Position(List<int> answers)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat());
        var source = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var trigger = new TriggeredAbility(source, table.Alice, Triggers.OnEnterBattlefieldSelf(source),
            effects: [new Effect("Choose a number from 1 to 4.", async ctx =>
                answers.Add(await ctx.Decisions.Ask(new ChooseNumber(table.Alice,
                    new DecisionContext(DecisionReason.X) { Source = source }, 1, 4))))]);
        table.Facade.Triggers.EnqueuePending(trigger);
        return table.Facade;
    }

    private static async Task<PromptDto> ReachReview(GameFacade facade)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await facade.StartFullGameAsync(rng: new GameRandom(Seed));
        var attempts = 0;
        while (true)
        {
            var read = prompts.Reader.ReadAsync().AsTask();
            if (await Task.WhenAny(read, facade.FullGameTask!).WaitAsync(HangGuard.Bound) != read)
            {
                await facade.FullGameTask!;
                throw new InvalidOperationException("The game ended before correction.");
            }
            var prompt = await read;
            if (!prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)))
                await Submit(facade, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
            else if (attempts++ == 9)
                return prompt;
            else
                await Submit(facade, prompt, new ChooseXCommand(5));
        }
    }

    private static async Task<PromptDto> ReadReview(ChannelReader<PromptDto> prompts)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)) && prompt.MinX == 1) return prompt;
        }
    }

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
