using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Majik.Core.Events;
using Majik.Core.Game;
using Xunit.Sdk;

namespace Majik.TestSupport;

/// <summary>Reports unchecked subscriber failures at the end of each test, including
/// those on standalone buses or on tables a test never disposed.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class CheckSubscriberFailuresAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest) => SubscriberFailures.BeginTest();

    public override void After(MethodInfo methodUnderTest) => SubscriberFailures.EndTest();
}

/// <summary>Creates a standalone bus whose subscriber failures xUnit checks.</summary>
public static class TestBus
{
    public static EventBus Create() => Watch((EventBus)GameBuilder.BuildDetached().Services.EventBus);

    public static T Watch<T>(T bus) where T : EventBus
    {
        new SubscriberFailures().Attach(bus, includeForks: false);
        return bus;
    }
}

internal sealed class SubscriberFailures
{
    private sealed class TestScope(TestScope? outer)
    {
        internal TestScope? Outer { get; } = outer;
        internal ConcurrentQueue<(SubscriberFailures Bus, List<ExceptionDispatchInfo> Batch)> FailedBatches { get; } = new();
    }

    private static readonly AsyncLocal<TestScope?> CurrentTest = new();

    private readonly TestScope? _test = CurrentTest.Value;
    private readonly object _gate = new();
    private List<ExceptionDispatchInfo>? _pending;

    internal static void BeginTest() => CurrentTest.Value = new(CurrentTest.Value);

    internal static void EndTest()
    {
        var test = CurrentTest.Value;
        if (test is null) return;
        CurrentTest.Value = test.Outer;
        List<ExceptionDispatchInfo>? failures = null;
        while (test.FailedBatches.TryDequeue(out var entry))
            if (entry.Bus.Take(entry.Batch) is { } pending) (failures ??= []).AddRange(pending);
        Throw(failures);
    }

    internal void Attach(EventBus bus, bool includeForks)
    {
        bus.OnHandlerError = Record;
        bus.CarryHandlerErrorIntoCopies = includeForks;
    }

    private void Record(Exception error, GameEvent _)
    {
        lock (_gate)
        {
            if (_pending is null)
            {
                _pending = [];
                (_test ?? CurrentTest.Value)?.FailedBatches.Enqueue((this, _pending));
            }
            _pending.Add(ExceptionDispatchInfo.Capture(error));
        }
    }

    private List<ExceptionDispatchInfo>? Take(List<ExceptionDispatchInfo>? batch = null)
    {
        lock (_gate)
        {
            // A game boundary may already have reported this batch.
            if (batch is not null && !ReferenceEquals(_pending, batch)) return null;
            var pending = _pending;
            _pending = null;
            return pending;
        }
    }

    internal void ThrowIfAny() => Throw(Take());

    internal static bool ExceptionIsUnwinding => Marshal.GetExceptionPointers() != IntPtr.Zero;

    private static void Throw(List<ExceptionDispatchInfo>? failures)
    {
        if (failures is not { Count: > 0 }) return;
        if (failures.Count == 1) failures[0].Throw();

        try
        {
            failures[0].Throw();
        }
        catch (Exception first)
        {
            throw new InvalidOperationException(
                $"{first.Message}{Environment.NewLine}Additional subscriber failures: {failures.Count - 1}.", first);
        }
    }
}
