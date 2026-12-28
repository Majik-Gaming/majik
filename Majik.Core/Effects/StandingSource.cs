using Majik.Core.Cards;

namespace Majik.Core.Effects;

/// <summary>
/// CR 604.1, 611.3a — whose static ability the registration being made is. The registration a card installs
/// while it is on the battlefield runs inside <see cref="Of"/>, so a rule store records the permanent beside its
/// entry and asks <see cref="IsLost"/> as it reads it. An entry made outside one (a resolved spell or ability, a
/// fact of the turn, an ability another object gave) has none and keeps its own duration (CR 611.2).
/// Installing is synchronous, so the scope is thread-local; it holds no game state.
/// </summary>
internal static class StandingSource
{
    [ThreadStatic] private static Permanent? t_current;

    internal static Permanent? Current => t_current;

    internal static Scope Of(Permanent? source)
    {
        var scope = new Scope(t_current);
        t_current = source;
        return scope;
    }

    /// <summary>CR 613.1f — the ability a standing entry came from is lost now, so the entry says nothing.</summary>
    internal static bool IsLost(Permanent? source) => source is { IsPresentOnBattlefield: false } or { HasLostItsOwnAbilities: true };

    internal readonly struct Scope(Permanent? previous) : IDisposable
    {
        public void Dispose() => t_current = previous;
    }
}
