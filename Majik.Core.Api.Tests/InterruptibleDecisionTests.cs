using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Collection(FuzzCollection.Name)]
public sealed class InterruptibleDecisionTests
{
    private static IDecisions Entry(GameFacade table) =>
        EntryBatch.ForDecision(null, table.Game.Services.Decisions, table.Alice.Zones.Library.CardsView[0]);

    private static YesNo Question(GameFacade table) =>
        new(table.Alice, new DecisionContext(DecisionReason.AsEnters, "Pay life?"));

    [Fact]
    public async Task DirectSubscribersDoNotReceiveAnOfferWithdrawnDuringFanOut()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var remote = table.AliceAgent();
        var stale = 0;
        remote.PromptRequested += kinds => { _ = table.Game.ConcedeWhenNextChecked(table.Bob); };
        remote.PromptRequested += _ => stale++;
        await Assert.ThrowsAsync<EntryBoardChanged>(() => Entry(table).Ask(Question(table)).WaitAsync(HangGuard.Bound));
        Assert.Equal(0, stale);
        Assert.False(remote.HasPending);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RemoteEntryReviewOrdersWithdrawalAndTheFinalEdit(bool submitFirst, bool forwardReview)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var remote = table.AliceAgent();
        var channel = table.Game.Services.Decisions;
        var decisions = new List<DecisionLogEntry>();
        channel.Decided += decisions.Add;
        var question = new ChooseNumber(table.Alice, new DecisionContext(DecisionReason.X), 1, 4);
        var attempts = 0;
        if (forwardReview)
        {
            // A decider can delegate only the final review to a remote editor.
            channel.Seat(table.Alice, new Examiner
            {
                Answer = _ => { attempts++; return Task.FromResult(5); },
                Editor = remote,
            }, SeatKind.Remote);
        }
        Task? edit = null;
        using var stop = new CancellationTokenSource();
        using var watcher = table.SubscribePrompts(prompt =>
        {
            if (++attempts <= 9)
            {
                remote.Submit(new ChooseXCommand(5) { PlayerId = table.Alice.Id });
                return;
            }
            var legal = new ChooseXCommand(3) { PlayerId = table.Alice.Id };
            if (submitFirst) edit = table.SubmitAsync(legal, stop.Token);
            _ = table.Game.ConcedeWhenNextChecked(table.Bob);
            if (!submitFirst) edit = table.SubmitAsync(legal, stop.Token);
        });
        await Assert.ThrowsAsync<EntryBoardChanged>(() => Entry(table).Ask(question).WaitAsync(HangGuard.Bound));
        Assert.Equal(10, attempts);
        Assert.Equal(9, channel.IllegalAnswers(SeatKind.Remote));
        Assert.Equal(0, channel.FallbacksTaken);
        Assert.False(remote.HasPending);
        Assert.False(remote.IsClosed);
        Assert.Single(table.Log.Actions, a => a.Command is LoggedDeparture);
        if (submitFirst)
        {
            Assert.Equal(3, Assert.Single(decisions).Answer);
            Assert.Single(table.Log.Actions, a => a.Command is ChooseXCommand);
            stop.Cancel(); // No driver is running to release the submitter at the next prompt.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => edit!);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => edit!);
            Assert.Empty(decisions);
            Assert.Single(table.Log.Actions);
        }
    }

    // A synchronous subscriber can submit through either surface before the
    // engine gets back from dispatch. The old pending state must already be gone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnqueueRetiresTheOfferBeforeReturningToTheSubscriber(bool direct)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var remote = table.AliceAgent();
        var channel = table.Game.Services.Decisions;
        var decisions = new List<DecisionLogEntry>();
        channel.Decided += decisions.Add;
        var losses = 0;
        table.EventBus.Subscribe<PlayerLostEvent>(_ => losses++);
        var stale = new ChooseYesNoCommand(true) { PlayerId = table.Alice.Id };
        Task? left = null;
        Task? submitted = null;
        var pending = true;
        var observers = 0;
        remote.PromptRequested += _ => observers++;
        using var watcher = table.SubscribePrompts(_ =>
        {
            if (left is not null) return;
            left = table.Game.ConcedeWhenNextChecked(table.Bob);
            pending = remote.HasPending || remote.ExpectedCommandKinds is not null || remote.PendingPayload is not null;
            if (direct)
            {
                try { remote.Submit(stale); submitted = Task.CompletedTask; }
                catch (Exception e) { submitted = Task.FromException(e); }
            }
            else submitted = table.SubmitAsync(stale);
        });

        using var later = table.SubscribePrompts(_ => observers++);
        var entry = Entry(table);
        using var old = new CancellationTokenSource();
        await Assert.ThrowsAsync<EntryBoardChanged>(() => entry.Ask(Question(table), old.Token).WaitAsync(HangGuard.Bound));
        await left!.WaitAsync(HangGuard.Bound);
        Assert.False(pending);
        await Assert.ThrowsAsync<InvalidOperationException>(() => submitted!);
        Assert.Equal(0, observers);
        Assert.Single(table.Log.Actions);
        Assert.Equal(1, losses);
        Assert.Empty(decisions);
        Assert.False(remote.IsClosed);
        var fresh = entry.Ask(Question(table));
        old.Cancel();
        Assert.True(remote.HasPending);
        remote.Submit(stale with { Answer = false });
        Assert.False(await fresh.WaitAsync(HangGuard.Bound));
        Assert.Equal(2, observers);
        Assert.False((bool)Assert.Single(decisions).Answer!);
    }

    [Fact]
    public async Task AMultiplayerSeatClosingAtPickupCannotReplaceAnAcceptedAnswer()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var remote = table.AliceAgent();
        remote.BeforeAnswerPickupForTest = () =>
        {
            remote.Close();
            return Task.CompletedTask;
        };
        var answer = Entry(table).Ask(Question(table));
        remote.Submit(new ChooseYesNoCommand(true) { PlayerId = table.Alice.Id });
        Assert.True(await answer.WaitAsync(HangGuard.Bound));
    }

    [Fact]
    public async Task AcceptedEntryIsDeliveredOnceEvenWhenTheBoardChangesBeforePickup()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Plague Engineer"], Battlefield: ["Swamp", "Swamp", "Swamp"]),
            new Seat(), new Seat());
        var facade = table.Facade;
        var remote = facade.AliceAgent();
        var offers = 0;
        Task? left = null;
        table.PreferNames.Add("Elf");
        table.Observe = prompt =>
        {
            if (prompt.ChoiceOptions?.Any(o => o.Label == "Elf") != true) return;
            offers++;
            remote.BeforeAnswerPickupForTest = () =>
            {
                remote.BeforeAnswerPickupForTest = null;
                left = facade.ConcedeAsync(table.Carol.Id);
                return Task.CompletedTask;
            };
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Plague Engineer"))));
        Assert.Empty(table.Problems);
        await left!.WaitAsync(HangGuard.Bound);
        Assert.Equal(1, offers);
        var commands = facade.Log.Actions.Select(a => a.Command).ToList();
        Assert.Single(commands.OfType<ChoiceCommand>());
        Assert.True(commands.IndexOf(commands.OfType<ChoiceCommand>().Single()) <
                    commands.IndexOf(Assert.Single(commands.OfType<LoggedDeparture>())));
        Assert.False(remote.IsClosed);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    public async Task OnlyCompletedRefusalsCountAndAnInterruptedCorrectionCannotFallback(int interruptAt, bool close)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(4));
        var channel = table.Game.Services.Decisions;
        var seat = new Examiner();
        channel.Seat(table.Alice, seat, SeatKind.Remote);
        var decisions = new List<DecisionLogEntry>();
        channel.Decided += decisions.Add;
        var puts = 0;
        Task? left = null;
        seat.Answer = _ =>
        {
            if (++puts < interruptAt) return Task.FromResult(-1);
            if (left is not null) return Task.FromResult(1);
            left = table.Game.ConcedeWhenNextChecked(table.Bob);
            if (close) throw new CorrectionSeatClosedException();
            return Task.FromResult(puts == 10 ? 1 : -1);
        };
        var question = new ChooseNumber(table.Alice, new DecisionContext(DecisionReason.X));
        await Assert.ThrowsAsync<EntryBoardChanged>(() => Entry(table).Ask(question));
        await left!.WaitAsync(HangGuard.Bound);
        Assert.Equal(interruptAt, puts);
        Assert.Equal(interruptAt - 1, channel.IllegalAnswers(SeatKind.Remote));
        Assert.Equal(0, channel.FallbacksTaken);
        Assert.Empty(decisions);
        Assert.Equal(1, await Entry(table).Ask(question));
        Assert.Single(decisions);
    }

    [Fact]
    public async Task AnObsoleteOperationReturningAnAnswerOnCancellationCannotDecideTheRetry()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        var channel = table.Game.Services.Decisions;
        var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var underGate = false;
        var seat = new Examiner { Answer = ct =>
        {
            ct.Register(() =>
            {
                underGate = Monitor.IsEntered(table.Game.InputGate);
                late.TrySetResult(99);
            });
            return late.Task;
        }};
        channel.Seat(table.Alice, seat);
        var decisions = new List<DecisionLogEntry>();
        channel.Decided += decisions.Add;
        var question = new ChooseNumber(table.Alice, new DecisionContext(DecisionReason.X));
        var first = Entry(table).Ask(question);
        var left = table.Game.ConcedeWhenNextChecked(table.Bob);
        await Assert.ThrowsAsync<EntryBoardChanged>(() => first.WaitAsync(HangGuard.Bound));
        await left.WaitAsync(HangGuard.Bound);
        Assert.Empty(decisions);
        Assert.False(underGate);
        seat.Answer = _ => Task.FromResult(7);
        Assert.Equal(7, await Entry(table).Ask(question));
        Assert.Equal(7, Assert.Single(decisions).Answer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CallerCancellationAndSeatTimeoutStayDistinct(bool cancel)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        using var stop = new CancellationTokenSource();
        var channel = table.Game.Services.Decisions;
        channel.Policy = channel.Policy with { Remote = channel.Policy.Remote with
            { Timeout = cancel ? Timeout.InfiniteTimeSpan : TimeSpan.Zero } };
        var decisions = new List<DecisionLogEntry>();
        channel.Decided += decisions.Add;
        var answer = Entry(table).Ask(Question(table), stop.Token);
        if (cancel)
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer.WaitAsync(HangGuard.Bound));
            Assert.Empty(decisions);
        }
        else
        {
            Assert.False(await answer.WaitAsync(HangGuard.Bound));
            Assert.Equal(AnswerOrigin.FallbackTimedOut, Assert.Single(decisions).Origin);
        }
        Assert.False(table.AliceAgent().HasPending);
        Assert.False(table.AliceAgent().IsClosed);
    }

    [Fact]
    public void WarmSynchronousAttemptsCompleteAtOnce() => WithTenThousandSynchronousAsks(static run => run());

    [OptimizedBuildFact]
    public void WarmSynchronousAttemptsDoNotAllocate() =>
        WithTenThousandSynchronousAsks(static run => Assert.Equal(0, AllocationMeasurement.MinimumBytes(run)));

    private static void WithTenThousandSynchronousAsks(Action<Action> check)
    {
        using var table = GameFacade.Create(FacadeSeats.Table(3));
        using var stop = new CancellationTokenSource();
        var channel = table.Game.Services.Decisions;
        var seat = new Examiner { Answer = static _ => Task.FromResult(1) };
        var question = new ChooseNumber(table.Alice, new DecisionContext(DecisionReason.X)
            { Entering = table.Alice.Zones.Library.CardsView[0] });
        void Run()
        {
            for (var i = 0; i < 10_000; i++)
                if (!channel.AskOf(seat, SeatKind.Bot, question, stop.Token).IsCompletedSuccessfully)
                    throw new InvalidOperationException("A synchronous answer yielded");
        }

        check(Run);
    }

    private sealed class Examiner : IDecider, ICorrectionDecider
    {
        public Func<CancellationToken, Task<int>> Answer { get; set; } = null!;
        public ICorrectionDecider? Editor { get; init; }
        public void NotifyRefusal(RefusedAnswer refusal) { }
        public Task<T> Decide<T>(Decision<T> question, CancellationToken ct) => (Task<T>)(object)Answer(ct);
        public Task<T> Correct<T>(DecisionCorrection<T> correction, CancellationToken ct) =>
            Editor?.Correct(correction, ct) ?? (Task<T>)(object)Answer(ct);
    }
}
