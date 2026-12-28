using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Decisions;

public sealed class TriggerTargetReadDecisionTests
{
    [Fact]
    public async Task EffectReadsBeforeBetweenAndAfterAnswersAreRecorded()
    {
        using var game = new TestGame();
        var probe = new Probe(game, "Sequential questions");
        var seatReads = 0;
        game.Services.Decisions.Seat(game.Alice, new SeatAnswer(_ =>
        {
            probe.Look();
            seatReads++;
            return Task.FromResult(true);
        }));

        await probe.Resolve(async () =>
        {
            probe.Look();
            Assert.Equal(1, probe.Findings);
            Assert.True(await game.Services.Decisions.Ask(Question(game.Alice)));
            Assert.Equal(1, probe.Findings);
            probe.Look();
            Assert.Equal(2, probe.Findings);
            Assert.True(await game.Services.Decisions.Ask(Question(game.Alice)));
            Assert.Equal(2, probe.Findings);
            probe.Look();
            Assert.Equal(3, probe.Findings);
        });

        Assert.Equal(2, seatReads);
        Assert.Equal(3, probe.Findings);
        probe.Look();
        Assert.Equal(3, probe.Findings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EffectReadsAreRecordedAfterASeatCancelsOrThrows(bool cancel)
    {
        using var game = new TestGame();
        using var cancellation = new CancellationTokenSource();
        var probe = new Probe(game, $"Interrupted question ({cancel})");
        game.Services.Decisions.Seat(game.Alice, new SeatAnswer(ct =>
        {
            probe.Look();
            if (!cancel) throw new SeatFault();
            cancellation.Cancel();
            return Task.FromCanceled<bool>(ct);
        }));

        await probe.Resolve(async () =>
        {
            var answer = game.Services.Decisions.Ask(Question(game.Alice), cancellation.Token);
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
            else await Assert.ThrowsAsync<SeatFault>(() => answer);

            Assert.Equal(0, probe.Findings);
            probe.Look();
        });

        Assert.Equal(1, probe.Findings);
    }

    [Fact]
    public async Task EffectReadsAreRecordedAfterTheAnsweringSeatLeaves()
    {
        using var game = new TestGame(carol: new());
        var probe = new Probe(game, "Departed seat");
        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? departure = null;
        game.Services.Decisions.Seat(game.Bob, new SeatAnswer(async ct =>
        {
            probe.Look();
            departure = game.Game.ConcedeWhenNextChecked(game.Bob);
            return await waiting.Task.WaitAsync(ct);
        }));

        await probe.Resolve(async () =>
        {
            var question = Question(game.Bob) with { Context = new(DecisionReason.May) { Origin = ChoiceOrigin.EachPlayer } };
            Assert.False(await game.Services.Decisions.Ask(question).WaitAsync(HangGuard.Bound));
            Assert.True(game.Bob.HasLost);
            Assert.Equal(0, probe.Findings);
            probe.Look();
        });

        Assert.True(departure?.IsCompletedSuccessfully);
        Assert.Equal(1, probe.Findings);
    }

    [Fact]
    public async Task FirstAnswerDoesNotResumeTheProbeWhileAnotherSeatIsStillAnswering()
    {
        using var game = new TestGame();
        var probe = new Probe(game, "Overlapping questions");
        var aliceReleased = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bobReleased = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Services.Decisions.Seat(game.Alice, new SeatAnswer(_ => aliceReleased.Task));
        game.Services.Decisions.Seat(game.Bob, new SeatAnswer(async _ =>
        {
            var answer = await bobReleased.Task;
            probe.Look();
            return answer;
        }));

        await probe.Resolve(async () =>
        {
            var first = game.Services.Decisions.Ask(Question(game.Alice));
            var second = game.Services.Decisions.Ask(Question(game.Bob));
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
            aliceReleased.SetResult(true);
            Assert.True(await first);
            bobReleased.SetResult(true);
            Assert.True(await second);
            Assert.Equal(0, probe.Findings);
            probe.Look();
        });

        Assert.Equal(1, probe.Findings);
    }

    [Fact]
    public async Task ASeatCanLookWhileCorrectingItsAnswer()
    {
        using var game = new TestGame();
        var probe = new Probe(game, "Answer correction");
        var readsWhileCorrecting = 0;
        game.Services.Decisions.Seat(game.Alice,
            new SeatAnswer(_ => throw new SeatFault(), correct: _ =>
            {
                probe.Look();
                readsWhileCorrecting++;
                return Task.FromResult(true);
            }), SeatKind.Remote);

        await probe.Resolve(async () =>
        {
            Assert.True(await game.Services.Decisions.Ask(new ReviewQuestion(game.Alice)));
            Assert.Equal(0, probe.Findings);
            probe.Look();
        });

        Assert.Equal(1, readsWhileCorrecting);
        Assert.Equal(1, probe.Findings);
    }

    [Fact]
    public async Task QuestionsDuringAnEffectAddNoAllocationsPerAnswer()
    {
        using var game = new TestGame();
        var probe = new Probe(game, "Question allocations");
        var question = Question(game.Alice);
        var work = 0;
        var accepted = 0;
        game.Services.Decisions.Seat(game.Alice, new SeatAnswer(_ =>
        {
            work++;
            return Task.FromResult(true);
        }));

        void AskBatch()
        {
            work = accepted = 0;
            for (var i = 0; i < 100; i++)
            {
                var answer = game.Services.Decisions.Ask(question);
                if (answer.IsCompletedSuccessfully && answer.GetAwaiter().GetResult()) accepted++;
            }
        }

        var baseline = AllocationMeasurement.MeasureBytes(AskBatch).ForGrowthBaseline();
        Assert.Equal((100, 100), (work, accepted));
        await probe.Resolve(() =>
        {
            AllocationMeasurement.MeasureBytes(AskBatch).AtMost(baseline);
            Assert.Equal((100, 100), (work, accepted));
            return ValueTask.CompletedTask;
        });

        Assert.Equal((100, 100), (work, accepted));
    }

    private static YesNo Question(Player player) => new(player, new(DecisionReason.May));

    private sealed record ReviewQuestion(Player Player) : Decision<bool>(Player, new(DecisionReason.May))
    {
        internal override string CorrectionReason => "Review the answer";
        public override bool Fallback => false;
        public override DecisionCheck Check(bool answer) => DecisionCheck.Legal;
    }

    private sealed class SeatAnswer(Func<CancellationToken, Task<bool>> answer,
        Func<CancellationToken, Task<bool>>? correct = null) : IDecider, ICorrectionDecider
    {
        public Task<T> Decide<T>(Decision<T> decision, CancellationToken ct) => (Task<T>)(object)answer(ct);
        public Task<T> Correct<T>(DecisionCorrection<T> correction, CancellationToken ct) => (Task<T>)(object)correct!(ct);
        public void NotifyRefusal(RefusedAnswer refusal) { }
    }

    private sealed class SeatFault : Exception;

    private sealed class Probe(TestGame game, string name)
    {
        private readonly TriggeredAbility _other = OtherAbility(game);

        public int Findings => TriggeredAbility.CrossTargetReads.Count(
            read => read == $"{name} read Target read witness's targets");

        public void Look() => _ = _other.ChosenTargets;

        public Task Resolve(Func<ValueTask> effect)
        {
            var source = game.Place(game.Alice, new Permanent(name, "", [CardType.Artifact]));
            var trigger = new TriggeredAbility(source, game.Alice, Triggers.OnEnterBattlefieldSelf(source),
                effects: [new Effect("Read another ability's targets", _ => effect())]);
            game.Services.Triggers.EnqueuePending(trigger);
            return game.ResolveAsync();
        }

        private static TriggeredAbility OtherAbility(TestGame game)
        {
            var source = game.Place(game.Bob, new Permanent("Target read witness", "", [CardType.Artifact]));
            var trigger = new TriggeredAbility(source, game.Bob, Triggers.OnEnterBattlefieldSelf(source));
            trigger.SetChosenTargets([[game.Alice]]);
            return trigger;
        }
    }
}
