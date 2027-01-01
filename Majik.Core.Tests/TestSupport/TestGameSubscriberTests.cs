using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Tests.TestSupport;

public class TestGameSubscriberTests
{
    [Fact]
    public async Task ResolvingTheTableRethrowsTheSubscriberAssertionWithItsStack()
    {
        using var game = new TestGame();
        game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        game.Services.EventBus.Publish(new GameStartedEvent());

        var failure = await Assert.ThrowsAsync<FailException>(game.ResolveAsync);
        Assert.Contains(nameof(FailInsideSubscriber), failure.StackTrace);
    }

    [Fact]
    public async Task AwaitingTheStepRethrowsAnAssertionFromAnEventItPublishes()
    {
        using var game = new TestGame();
        game.Services.EventBus.Subscribe<StepStartedEvent>(FailInsideSubscriber);

        await Assert.ThrowsAsync<FailException>(() => game.BeginStepAsync(StepStateType.Upkeep));
    }

    /// <summary>Each way a test waits for the game reports before it gives the result back.</summary>
    public static TheoryData<string, Func<TestGame, Task>> Boundaries => new()
    {
        { nameof(TestGame.EnterAsync), game => game.EnterAsync(game.Alice, "Forest") },
        { nameof(TestGame.ActAsync), game => game.ActAsync(game.Alice, PriorityAction.Pass) },
        { nameof(TestGame.ResolveAsync), game => game.ResolveAsync() },
        { nameof(TestGame.BeginStepAsync), game => game.BeginStepAsync(StepStateType.Upkeep) },
        { nameof(TestGame.RunTurnAsync), game => game.RunTurnAsync(game.Alice) },
        { nameof(TestGame.PlayFromStartAsync), game => game.PlayFromStartAsync(turns: 0) },
        { nameof(TestGame.PlayOnAsync), game => game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2) },
        { nameof(TestGame.CheckStateBasedActions), game => { game.CheckStateBasedActions(); return Task.CompletedTask; } },
    };

    [Theory]
    [MemberData(nameof(Boundaries), DisableDiscoveryEnumeration = true)]
    public async Task EveryBoundaryOfTheTableReports(string boundary, Func<TestGame, Task> wait)
    {
        var deck = Enumerable.Repeat("Plains", 9).ToArray();
        using var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck));
        game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        game.Services.EventBus.Publish(new GameStartedEvent());

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => wait(game));
        Assert.True((failure.InnerException ?? failure) is FailException, $"{boundary}: {failure}");
        await game.ResolveAsync();
    }

    [Fact]
    public async Task PlayingFromTheStartRethrowsAnAwaitedSubscriberAssertion()
    {
        var deck = Enumerable.Repeat("Plains", 7).ToArray();
        using var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck));
        game.Services.EventBus.Subscribe<OpeningHandCheckEvent>(async check =>
        {
            await Task.Yield();
            if (ReferenceEquals(check.Player, game.Alice)) FailInsideSubscriber(check);
        });

        await Assert.ThrowsAsync<FailException>(() => game.PlayFromStartAsync(turns: 0));
    }

    [Fact]
    public void DisposingTheTableRethrowsTheSubscriberAssertion()
    {
        var game = new TestGame();
        game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        game.Services.EventBus.Publish(new GameStartedEvent());

        Assert.Throws<FailException>(game.Dispose);
    }

    [Fact]
    public void DisposalDuringUnwindPreservesTheTestException()
    {
        var hook = new CheckSubscriberFailuresAttribute();
        var method = (MethodInfo)MethodBase.GetCurrentMethod()!;
        hook.Before(method);
        try
        {
            var original = new ArgumentException("test body");
            Assert.Same(original, Assert.Throws<ArgumentException>((Action)(() =>
            {
                using var game = new TestGame();
                game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
                game.Services.EventBus.Publish(new GameStartedEvent());
                throw original;
            })));
        }
        finally
        {
            Assert.Throws<FailException>(() => hook.After(method));
        }
    }

    [Fact]
    public void DisposalReportsTheFirstFailureAndTheNumberOfOtherFailures()
    {
        var first = new ArgumentException("first subscriber");
        var game = new TestGame();
        var bus = game.Services.EventBus;
        Action<GameStartedEvent> firstSubscriber = _ => throw first;
        bus.Subscribe(firstSubscriber);
        bus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        bus.Publish(new GameStartedEvent());
        bus.Publish(new GameStartedEvent());

        var failure = Assert.Throws<InvalidOperationException>(game.Dispose);
        Assert.Same(first, failure.InnerException);
        Assert.Contains("Additional subscriber failures: 3.", failure.Message);
    }

    [Fact]
    public async Task TheTestBoundaryChecksAStandaloneBusAndAnUndisposedTable()
    {
        var hook = new CheckSubscriberFailuresAttribute();
        var method = (MethodInfo)MethodBase.GetCurrentMethod()!;
        hook.Before(method);
        var game = new TestGame();
        game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        game.Services.EventBus.Publish(new GameStartedEvent());
        await Assert.ThrowsAsync<FailException>(game.ResolveAsync);

        var bus = TestBus.Create();
        bus.Subscribe<GameStartedEvent>(_ => Assert.Fail("first unchecked subscriber"));
        bus.Publish(new GameStartedEvent());
        game.Services.EventBus.Publish(new GameStartedEvent());

        var failure = Assert.Throws<InvalidOperationException>(() => hook.After(method));
        Assert.IsType<FailException>(failure.InnerException);
        Assert.Contains("first unchecked subscriber", failure.Message);
        Assert.Contains("Additional subscriber failures: 1.", failure.Message);
        game.Dispose();
    }

    [Fact]
    public async Task DisposalDuringAnAsyncUnwindPreservesTheTestException()
    {
        var original = new ArgumentException("test body");
        var hook = new CheckSubscriberFailuresAttribute();
        var method = typeof(TestGameSubscriberTests).GetMethod(nameof(DisposalDuringAnAsyncUnwindPreservesTheTestException))!;
        hook.Before(method);

        Assert.Same(original, await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            using var game = new TestGame();
            game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
            await Task.Yield();
            game.Services.EventBus.Publish(new GameStartedEvent());
            throw original;
        }));
        Assert.Throws<FailException>(() => hook.After(method));
    }

    // xUnit makes the test class, and with it a table in a field, before it calls the hook.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATableMadeBeforeTheHookReportsInTheTestThatIsRunning(bool failsBeforeTheHook)
    {
        var hook = new CheckSubscriberFailuresAttribute();
        var method = (MethodInfo)MethodBase.GetCurrentMethod()!;
        OutsideAnyTest.Run(() =>
        {
            var game = new TestGame();
            game.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
            if (failsBeforeTheHook) game.Services.EventBus.Publish(new GameStartedEvent());
            hook.Before(method);
            game.Services.EventBus.Publish(new GameStartedEvent());
            Assert.ThrowsAny<Exception>(() => hook.After(method));
            hook.Before(method);
            hook.After(method);
            return true;
        });
    }

    [Fact]
    public void ATableSharedByTestsReportsInTheTestThatIsRunning()
    {
        var hook = new CheckSubscriberFailuresAttribute();
        var method = (MethodInfo)MethodBase.GetCurrentMethod()!;
        hook.Before(method);
        var shared = new TestGame();
        shared.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        hook.After(method);

        hook.Before(method);
        shared.Services.EventBus.Publish(new GameStartedEvent());
        Assert.Throws<FailException>(() => hook.After(method));
        shared.Dispose();
    }

    [Fact]
    public async Task AFailureOnTheForkReachesTheSourceTable()
    {
        using var game = new TestGame();
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent());
        fork.Bus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        fork.Bus.Publish(new GameStartedEvent());

        await Assert.ThrowsAsync<FailException>(game.ResolveAsync);
    }

    [Fact]
    public async Task AFailureOnTheSecondTableBelongsToThatTable()
    {
        using var first = new TestGame();
        using var second = new TestGame();
        second.Services.EventBus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        second.Services.EventBus.Publish(new GameStartedEvent());

        await first.ResolveAsync();
        await Assert.ThrowsAsync<FailException>(second.ResolveAsync);
    }

    [Fact]
    public void TestTeardownReportsSubscriberAndContainedFailuresTogether()
    {
        var contained = new ArgumentException("contained fault");
        var hook = new WithContainedFaultCheck(contained);
        var method = (MethodInfo)MethodBase.GetCurrentMethod()!;
        hook.Before(method);
        var bus = TestBus.Create();
        bus.Subscribe<GameStartedEvent>(FailInsideSubscriber);
        bus.Publish(new GameStartedEvent());

        var failures = Assert.Throws<AggregateException>(() => hook.After(method));
        Assert.Collection(failures.InnerExceptions,
            subscriber => Assert.Contains(nameof(FailInsideSubscriber), Assert.IsType<FailException>(subscriber).StackTrace),
            fault => Assert.Same(contained, fault));
    }

    private sealed class WithContainedFaultCheck(Exception failure) : CheckSubscriberFailuresAttribute
    {
        protected override Action StartContainedFaultCheck(MethodInfo methodUnderTest) => () => throw failure;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FailInsideSubscriber(GameEvent _) => Assert.Fail("subscriber assertion");
}
