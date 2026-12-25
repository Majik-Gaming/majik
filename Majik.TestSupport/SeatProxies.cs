using System.Reflection;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;

namespace Majik.TestSupport;

/// <summary>A proxied seat whose inner agent answers entry decisions itself. Public only because
/// <see cref="DispatchProxy"/> implements it from a generated assembly.</summary>
public interface IEntryDecisionSeat : IPlayerAgent, IEntryDecisionAgent;

/// <summary><see cref="IEntryDecisionSeat"/> for an agent that judges casts too.</summary>
public interface ICastJudgingSeat : ICastJudgingAgent;

/// <inheritdoc cref="ICastJudgingSeat"/>
public interface IJudgingEntrySeat : ICastJudgingAgent, IEntryDecisionSeat;

/// <summary>
/// The one place a test wraps a seat in a <see cref="DispatchProxy"/>. A seat may implement more than
/// <see cref="IPlayerAgent"/> (<see cref="IEntryDecisionAgent"/> is how a bot answers "as this enters"
/// choices, CR 614.12), and a proxy of <see cref="IPlayerAgent"/> alone drops the rest, so the wrapped
/// seat plays another game than the one a player meets. <c>SeatWrapperGuardTests</c> fails on a proxy
/// made anywhere else.
/// </summary>
public static class SeatProxies
{
    /// <summary>A <typeparamref name="TProxy"/> that takes every role <paramref name="inner"/> takes.
    /// The caller gives it <paramref name="inner"/> to forward to. Null: a recorder with nothing
    /// inside, a plain <see cref="IPlayerAgent"/>.</summary>
    public static IPlayerAgent Over<TProxy>(IPlayerAgent? inner) where TProxy : DispatchProxy
    {
        IPlayerAgent proxy = (inner is IEntryDecisionAgent, inner is ICastJudgingAgent) switch
        {
            (true, true) => DispatchProxy.Create<IJudgingEntrySeat, TProxy>(),
            (true, false) => DispatchProxy.Create<IEntryDecisionSeat, TProxy>(),
            (false, true) => DispatchProxy.Create<ICastJudgingSeat, TProxy>(),
            _ => DispatchProxy.Create<IPlayerAgent, TProxy>(),
        };
        if (inner is not null) RequireEveryRole(inner, proxy);
        return proxy;
    }

    /// <summary>The engine interfaces an agent of <paramref name="agent"/> implements besides
    /// <see cref="IPlayerAgent"/>: what the engine may test for, so what a wrapper must keep.</summary>
    public static IReadOnlyList<Type> OptionalRoles(Type agent) => agent.GetInterfaces()
        .Where(role => role != typeof(IPlayerAgent)
            && role.Assembly.GetName().Name!.StartsWith("Majik.", StringComparison.Ordinal)
            && role.Assembly != typeof(SeatProxies).Assembly)
        .ToList();

    /// <summary>Throws when <paramref name="wrapper"/> drops a role of <paramref name="inner"/>.</summary>
    public static void RequireEveryRole(IPlayerAgent inner, IPlayerAgent wrapper)
    {
        var dropped = OptionalRoles(inner.GetType()).Where(role => !role.IsInstanceOfType(wrapper)).ToList();
        if (dropped.Count > 0)
            throw new NotSupportedException(
                $"A wrapper around {inner.GetType().Name} drops {string.Join(", ", dropped.Select(r => r.Name))}. "
                + "Give it that interface (SeatProxies).");
    }
}
