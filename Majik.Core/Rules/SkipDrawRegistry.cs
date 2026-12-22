using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Rules;

/// <summary>
/// CR 117.5 / 614.12 — process-level registry for "skip your draw step"
/// effects (Necropotence, Yawgmoth's Bargain, Dauthi Slayer, etc.). The
/// turn driver consults <see cref="ShouldSkipDraw(Player)"/> before
/// drawing the active player's normal draw-step card; when any
/// registered predicate matches the active player, the draw is skipped.
///
/// Modelled on <see cref="FlashGrantRegistry"/> — grants are token-keyed
/// so multiple sources can stack without trampling each other, and any
/// single matching predicate is enough to suppress the draw. Registered
/// via a card's static-ability lifecycle while its source is on the
/// battlefield; callers Remove on the source leaving the battlefield.
///
/// <para>
/// The backing state is scoped per-game via an
/// <see cref="AmbientRegistryStore{TStore}"/> /
/// <see cref="Majik.Core.Game.Game.EnterScope"/> (same pattern as
/// <see cref="CastingRestrictions"/>): concurrent matches see independent
/// state, and direct-construction tests resolve a process-wide fallback so
/// the static call sites keep working unchanged.
/// </para>
///
/// Tests that mutate the registry should call <see cref="Clear"/> in a
/// fixture/dispose path to avoid leakage across cases.
/// </summary>
public static class SkipDrawRegistry
{
    /// <summary>Per-game store: the token-keyed grant list and its lock.</summary>
    public sealed class Store
    {
        internal readonly List<(object Token, Func<Player, bool> Predicate, Majik.Core.Cards.Permanent? Source)> Grants = new();
        internal readonly object Gate = new();

        /// <summary>#5824 — a copy of the game skips the same draws (CR 504.1, 614.10).</summary>
        internal void CarryInto(Store copy, SimRebinder rebinder)
        {
            lock (Gate)
                foreach (var (token, predicate, source) in Grants)
                    copy.Grants.Add((rebinder.Bound(token), rebinder.Bound(predicate),
                        source is null ? null : rebinder.Bound(source)));
        }
    }

    private static readonly AmbientRegistryStore<Store> _ambient = new();

    private static Store Current => _ambient.Current;

    /// <summary>Install a fresh per-game store. See <see cref="Majik.Core.Game.GameRegistries"/>.</summary>
    public static IDisposable PushScope() => _ambient.Push(new Store());

    /// <summary>Install a game's own store (<see cref="Majik.Core.Game.GameRegistries"/>).</summary>
    internal static IDisposable PushScope(Store store) => _ambient.Push(store);

    /// <summary>
    /// Register a skip-draw predicate keyed by <paramref name="token"/>.
    /// Idempotent for the same token — re-registering replaces the prior
    /// predicate so the latest one wins.
    /// </summary>
    public static void AddSkip(object token, Func<Player, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(predicate);
        var store = Current;
        lock (store.Gate)
        {
            for (int i = 0; i < store.Grants.Count; i++)
            {
                if (ReferenceEquals(store.Grants[i].Token, token))
                {
                    store.Grants[i] = (token, predicate, StandingSource.Current);
                    return;
                }
            }
            store.Grants.Add((token, predicate, StandingSource.Current));
        }
    }

    /// <summary>
    /// CR 117.5, 611.3a, 708.2a — "Skip your draw step" as the static ability of
    /// <paramref name="source"/>: its controller's draw step is skipped while it is
    /// on the battlefield face up. The card owns the lifetime
    /// (<see cref="Majik.Core.Cards.BattlefieldRegistrations"/>), so nothing is in the
    /// store while it is in a hand or library, or face down. Disposing the result takes
    /// the registration away for good.
    /// </summary>
    internal static IDisposable WhileOnBattlefield(Majik.Core.Cards.Card source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var entry = new Majik.Core.Cards.BattlefieldRegistrations.Entry(() =>
        {
            var token = new object();
            AddSkip(token, p => ReferenceEquals(p, source.Controller));
            return () => RemoveSkip(token);
        });
        source.InstallBattlefieldRegistration(entry);
        return new Removal(source, entry);
    }

    private sealed class Removal(Majik.Core.Cards.Card source, Majik.Core.Cards.BattlefieldRegistrations.Entry entry) : IDisposable
    {
        public void Dispose() => source.RemoveBattlefieldRegistration(entry);
    }

    /// <summary>
    /// Remove the skip-draw predicate registered under
    /// <paramref name="token"/>. Used when a source permanent leaves the
    /// battlefield. Idempotent (no-op if the token isn't registered).
    /// </summary>
    public static void RemoveSkip(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.Grants.RemoveAll(g => ReferenceEquals(g.Token, token));
        }
    }

    /// <summary>
    /// True if any registered predicate matches the given player —
    /// i.e. that player's draw step should be skipped this turn. Returns
    /// false for null input or when no grant matches.
    /// </summary>
    public static bool ShouldSkipDraw(Player player)
    {
        if (player == null) return false;
        var store = Current;
        lock (store.Gate)
        {
            foreach (var (_, predicate, source) in store.Grants)
            {
                if (StandingSource.IsLost(source)) continue;
                bool match;
                try { match = predicate(player); }
                catch { match = false; }
                if (match) return true;
            }
            return false;
        }
    }

    /// <summary>Reset the active store. Test-only.</summary>
    public static void Clear()
    {
        var store = Current;
        lock (store.Gate)
        {
            store.Grants.Clear();
        }
    }
}
