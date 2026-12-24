using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.TestSupport;

/// <summary>
/// Runs a test's cases again, outside xUnit, so a proof check can watch the games they play (#4886, #6317). A
/// harness hands each game it builds to <see cref="Attach"/>; the replay's observer sees only the games of its
/// own flow, and an ordinary test run has none.
/// </summary>
public static class ProofCases
{
    private static readonly AsyncLocal<Action<Game>?> Watching = new();

    /// <summary>Lets the replay running this flow watch <paramref name="game"/>.</summary>
    public static void Attach(Game game) => Watching.Value?.Invoke(game);

    /// <summary>The argument lists <paramref name="method"/> runs with: <paramref name="which"/>'s alone when
    /// given. A test that is skipped, has no runnable case or cannot be run here is refused.</summary>
    public static IReadOnlyList<object[]> Of(MethodInfo method, DataAttribute? which, string test)
    {
        if (method.GetCustomAttribute<FactAttribute>() is not { Skip: null } fact)
            throw new InvalidOperationException($"{test}: a proof must be a test that runs.");
        if (method.ReturnType == typeof(void) && method.IsDefined(typeof(AsyncStateMachineAttribute)))
            throw new InvalidOperationException($"{test}: an async proof must return a task.");
        if (!method.IsStatic && Constructor(method.DeclaringType!) is null)
            throw new InvalidOperationException($"{test}: a proof's class needs no constructor argument but the output helper.");
        // A filtered card run (tools/card-guards.sh) narrows the theory rows; a proof check needs every one.
        using var everyCard = CardFilter.EveryCard();
        var cases = fact is TheoryAttribute
            ? (which is null ? method.GetCustomAttributes<DataAttribute>() : [which])
                .Where(data => data.Skip is null).SelectMany(data => data.GetData(method)).ToArray()
            : new[] { Array.Empty<object>() };
        if (cases.Length == 0)
            throw new InvalidOperationException($"{test}: a proof needs a runnable theory case.");
        return cases;
    }

    /// <summary>Runs one case on its own flow, with its hooks and lifetime, showing <paramref name="watch"/> every
    /// game a harness attaches. Returns what the test threw, or null when it passed.</summary>
    public static Exception? Run(MethodInfo method, object[] arguments, Action<Game>? watch, string test,
        Action<ICard>? builtForGame = null)
    {
        var type = method.DeclaringType!;
        var hooks = type.Assembly.GetCustomAttributes<BeforeAfterTestAttribute>()
            .Concat(type.GetCustomAttributes<BeforeAfterTestAttribute>())
            .Concat(method.GetCustomAttributes<BeforeAfterTestAttribute>())
            .ToArray();
        return OutsideAnyTest.Run(() =>
            RunWatchedAsync(method, arguments, hooks, watch, test, builtForGame).GetAwaiter().GetResult());
    }

    private static async Task<Exception?> RunWatchedAsync(MethodInfo method, object[] arguments,
        IReadOnlyList<BeforeAfterTestAttribute> hooks, Action<Game>? watch, string test, Action<ICard>? builtForGame)
    {
        using var audit = builtForGame is null ? null : ConstructionAudit.Begin(builtForGame);
        Watching.Value = watch;
        try
        {
            return await RunCaseAsync(method, arguments, hooks, test).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // A hook (notably the contained-fault check), constructor or disposal
            // can itself assert. That is never a lost game outcome.
            return new InvalidOperationException($"{test}: proof setup or teardown failed.", e);
        }
    }

    /// <summary>Throws what <see cref="Run"/> returned, with the test's own stack.</summary>
    public static void Rethrow(Exception? failure)
    {
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    private static ConstructorInfo? Constructor(Type type) =>
        type.GetConstructors().FirstOrDefault(c => c.GetParameters() is var parameters
            && (parameters.Length == 0 || parameters.Length == 1 && parameters[0].ParameterType == typeof(ITestOutputHelper)));

    private static async Task<Exception?> RunCaseAsync(MethodInfo method, object[] arguments,
        IReadOnlyList<BeforeAfterTestAttribute> hooks, string test)
    {
        object? instance = null;
        var started = new Stack<BeforeAfterTestAttribute>();
        try
        {
            if (!method.IsStatic)
            {
                var constructor = Constructor(method.DeclaringType!)!;
                instance = constructor.Invoke(constructor.GetParameters().Length == 0 ? null : [new Silent()]);
            }
            if (instance is IAsyncLifetime lifetime)
                await lifetime.InitializeAsync().ConfigureAwait(false);
            foreach (var hook in hooks)
            {
                hook.Before(method);
                started.Push(hook);
            }
            try
            {
                switch (method.Invoke(instance, arguments))
                {
                    case Task task:
                        await task.ConfigureAwait(false);
                        break;
                    case ValueTask task:
                        await task.ConfigureAwait(false);
                        break;
                    case null when method.ReturnType == typeof(void):
                        break;
                    default:
                        throw new InvalidOperationException($"{test}: unsupported proof return type.");
                }
                return null;
            }
            catch (Exception e)
            {
                return e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            }
        }
        finally
        {
            try
            {
                foreach (var hook in started) hook.After(method);
            }
            finally
            {
                if (instance is IAsyncLifetime lifetime) await lifetime.DisposeAsync().ConfigureAwait(false);
                if (instance is IDisposable disposable) disposable.Dispose();
            }
        }
    }

    private sealed class Silent : ITestOutputHelper
    {
        public void WriteLine(string message) { }
        public void WriteLine(string format, params object[] args) { }
    }
}
