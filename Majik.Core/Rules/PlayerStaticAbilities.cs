using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Rules;

/// <summary>
/// CR 702.11 / CR 113 — process-level registry for <em>player-targeted</em>
/// static-ability grants imposed by other game objects (e.g. Leyline of
/// Sanctity's "You have hexproof"; future True Believer / Mana Maze rider
/// support).
///
/// Player keywords are tracked per (player, source-token) so multiple
/// sources can stack without trampling each other; a player is treated as
/// having the keyword iff at least one entry targeting them is currently
/// registered. The keyword is binary — two Leylines registering hexproof
/// against the same player is idempotent (CR 702.11b — having a keyword
/// twice has no extra effect).
///
/// The registry is a singleton-style static service keyed by reference
/// equality on the source token. <see cref="PlayerHexproofEffect"/> is
/// the canonical caller — it registers/unregisters as its source
/// permanent enters/leaves the battlefield via
/// <see cref="Majik.Core.Events.CardMovedEvent"/>.
///
/// <see cref="ActionValidator"/> consults
/// <see cref="HasHexproof(Player)"/> when validating a spell or activated-
/// ability cast that names a player target: when the target has hexproof
/// and the controller differs from the target, the cast is rejected with
/// <see cref="RuleViolation"/> 702.11. <see cref="Player.HasHexproof"/>
/// proxies the same check for any non-validator caller.
///
/// Tests that mutate the registry should call <see cref="Clear"/> in a
/// fixture/dispose path to avoid leakage across cases.
/// </summary>
public static class PlayerStaticAbilities
{
    /// <summary>Per-game store: the token/player hexproof grant list and lock.</summary>
    public sealed class Store
    {
        // Each entry: (token, player). A player has hexproof while at least
        // one entry targeting them exists.
        internal readonly List<(object Token, Player Player, Cards.Permanent? Source)> Hexproof = new();

        // CR 702.18 — player-level SHROUD (Solitary Confinement's "You have
        // shroud"). Like hexproof, but blocks ALL targeting (including the
        // player's own spells/abilities), not just opponents'.
        internal readonly List<(object Token, Player Player, Cards.Permanent? Source)> Shroud = new();

        // CR 702.16 — player-level PROTECTION FROM A CARD TYPE (Serra's
        // Emissary's "You ... have protection from the chosen card type").
        // Each entry pairs the source token with the protected player and the
        // chosen card type; a player has protection from a type while any
        // entry naming both survives.
        internal readonly List<(object Token, Player Player, Cards.Types.CardType Type, Cards.Permanent? Source)> ProtectionFromCardType = new();

        // CR 702.11d — player-level "hexproof from [quality]" (Veil of Summer's
        // "you ... gain hexproof from blue and from black"). One entry per quality.
        internal readonly List<(object Token, Player Player, ProtectionQuality Quality, Cards.Permanent? Source)> HexproofFrom = new();

        internal readonly object Gate = new();

        /// <summary>#5824 — a copy of the game gives its players the same
        /// keywords (CR 702.11, 702.16, 702.18).</summary>
        internal void CarryInto(Store copy, SimRebinder rebinder)
        {
            lock (Gate)
            {
                foreach (var (token, player, source) in Hexproof)
                    copy.Hexproof.Add((rebinder.Bound(token), rebinder.Bound(player),
                        source is null ? null : rebinder.Bound(source)));
                foreach (var (token, player, source) in Shroud)
                    copy.Shroud.Add((rebinder.Bound(token), rebinder.Bound(player),
                        source is null ? null : rebinder.Bound(source)));
                foreach (var (token, player, type, source) in ProtectionFromCardType)
                    copy.ProtectionFromCardType.Add((rebinder.Bound(token), rebinder.Bound(player), type,
                        source is null ? null : rebinder.Bound(source)));
                foreach (var (token, player, quality, source) in HexproofFrom)
                    copy.HexproofFrom.Add((rebinder.Bound(token), rebinder.Bound(player), rebinder.Bound(quality),
                        source is null ? null : rebinder.Bound(source)));
            }
        }
    }

    private static readonly AmbientRegistryStore<Store> _ambient = new();

    private static Store Current => _ambient.Current;

    /// <summary>Install a fresh per-game store. See <see cref="Majik.Core.Game.GameRegistries"/>.</summary>
    public static IDisposable PushScope() => _ambient.Push(new Store());

    /// <summary>Install a game's own store (<see cref="Majik.Core.Game.GameRegistries"/>).</summary>
    internal static IDisposable PushScope(Store store) => _ambient.Push(store);

    /// <summary>
    /// Register a hexproof grant on <paramref name="player"/>, keyed by
    /// <paramref name="token"/>. Idempotent for the same (token, player)
    /// pair — re-registering does not add a second entry. Multiple
    /// distinct tokens granting hexproof against the same player stack
    /// without trampling; <see cref="HasHexproof"/> returns true while
    /// any entry survives.
    /// </summary>
    public static void AddHexproof(object token, Player player)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(player);
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.Hexproof)
            {
                if (ReferenceEquals(entry.Token, token)
                    && ReferenceEquals(entry.Player, player))
                {
                    return;
                }
            }
            store.Hexproof.Add((token, player, StandingSource.Current));
        }
    }

    /// <summary>
    /// Remove every hexproof grant registered under
    /// <paramref name="token"/> (across all players). Used when the
    /// source permanent leaves the battlefield.
    /// </summary>
    public static void RemoveHexproof(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.Hexproof.RemoveAll(e => ReferenceEquals(e.Token, token));
        }
    }

    /// <summary>
    /// True if at least one registered grant currently gives
    /// <paramref name="player"/> player-hexproof (CR 702.11).
    /// </summary>
    public static bool HasHexproof(Player player)
    {
        if (player == null) return false;
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.Hexproof)
            {
                if (ReferenceEquals(entry.Player, player) && !StandingSource.IsLost(entry.Source)) return true;
            }
            return false;
        }
    }

    // ── CR 702.18 — player-level SHROUD ──────────────────────────────────────

    /// <summary>
    /// Register a shroud grant on <paramref name="player"/>, keyed by
    /// <paramref name="token"/> (Solitary Confinement's "You have shroud").
    /// Idempotent for the same (token, player) pair. Unlike hexproof, shroud
    /// blocks ALL targeting — including the player's own spells/abilities
    /// (CR 702.18a).
    /// </summary>
    public static void AddShroud(object token, Player player)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(player);
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.Shroud)
            {
                if (ReferenceEquals(entry.Token, token)
                    && ReferenceEquals(entry.Player, player))
                {
                    return;
                }
            }
            store.Shroud.Add((token, player, StandingSource.Current));
        }
    }

    /// <summary>Remove every shroud grant registered under
    /// <paramref name="token"/>. Used when the source leaves the
    /// battlefield (or the until-end-of-turn grant expires).</summary>
    public static void RemoveShroud(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.Shroud.RemoveAll(e => ReferenceEquals(e.Token, token));
        }
    }

    /// <summary>True if at least one registered grant currently gives
    /// <paramref name="player"/> player-shroud (CR 702.18).</summary>
    public static bool HasShroud(Player player)
    {
        if (player == null) return false;
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.Shroud)
            {
                if (ReferenceEquals(entry.Player, player) && !StandingSource.IsLost(entry.Source)) return true;
            }
            return false;
        }
    }

    // ── CR 702.11d — player-level HEXPROOF FROM [quality] ─────────────────────

    /// <summary>Register "hexproof from <paramref name="quality"/>" on
    /// <paramref name="player"/>, keyed by <paramref name="token"/>.</summary>
    public static void AddHexproofFrom(object token, Player player, ProtectionQuality quality)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(quality);
        var store = Current;
        lock (store.Gate)
        {
            if (store.HexproofFrom.Any(e => ReferenceEquals(e.Token, token) && ReferenceEquals(e.Player, player) && e.Quality == quality))
                return;
            store.HexproofFrom.Add((token, player, quality, StandingSource.Current));
        }
    }

    /// <summary>Remove every hexproof-from grant registered under <paramref name="token"/>.</summary>
    public static void RemoveHexproofFrom(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.HexproofFrom.RemoveAll(e => ReferenceEquals(e.Token, token));
        }
    }

    /// <summary>The qualities <paramref name="player"/> has hexproof from
    /// (CR 702.11d); read by <see cref="Targetability"/> only.</summary>
    internal static IReadOnlyList<ProtectionQuality> HexproofFromQualities(Player player)
    {
        if (player == null) return Array.Empty<ProtectionQuality>();
        var store = Current;
        lock (store.Gate)
        {
            return store.HexproofFrom.Where(e => ReferenceEquals(e.Player, player) && !StandingSource.IsLost(e.Source))
                .Select(e => e.Quality).ToList();
        }
    }

    // ── CR 702.16 — player-level PROTECTION FROM A CARD TYPE ──────────────────

    /// <summary>
    /// Register a "protection from <paramref name="type"/>" grant on
    /// <paramref name="player"/>, keyed by <paramref name="token"/> (Serra's
    /// Emissary's player half). Idempotent for the same (token, player, type)
    /// triple — re-registering the same chosen type does not add a duplicate.
    /// A single source granting protection from two different types (rare)
    /// registers two entries under the same token.
    /// </summary>
    public static void AddProtectionFromCardType(object token, Player player, Cards.Types.CardType type) =>
        AddProtectionFromCardType(token, player, type, null);

    internal static void AddProtectionFromCardType(object token, Player player, Cards.Types.CardType type, Cards.Permanent? source)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(player);
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.ProtectionFromCardType)
            {
                if (ReferenceEquals(entry.Token, token)
                    && ReferenceEquals(entry.Player, player)
                    && entry.Type == type)
                {
                    return;
                }
            }
            store.ProtectionFromCardType.Add((token, player, type, source ?? StandingSource.Current));
        }
    }

    /// <summary>Remove every protection-from-card-type grant registered under
    /// <paramref name="token"/> (across all players / types).</summary>
    public static void RemoveProtectionFromCardType(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.ProtectionFromCardType.RemoveAll(e => ReferenceEquals(e.Token, token));
        }
    }

    /// <summary>True if at least one registered grant currently gives
    /// <paramref name="player"/> player-level protection from
    /// <paramref name="type"/> (CR 702.16). A spell/ability whose source is of
    /// that card type can't target the player; combat/spell damage from such a
    /// source is prevented.</summary>
    internal static bool HasProtectionFromCardType(Player player, Cards.Types.CardType type,
        Effects.PaymentDamageView? payment = null)
    {
        if (player == null) return false;
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.ProtectionFromCardType)
            {
                if (!ReferenceEquals(entry.Player, player) || entry.Type != type
                    || StandingSource.IsLost(entry.Source)) continue;
                // CR 611.3b, 702.16e. Check each grant independently. A grant
                // without a known source cannot be relied on after a departure.
                if (payment is null || payment.GrantSurvives(entry.Source, player)) return true;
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
            store.Hexproof.Clear();
            store.Shroud.Clear();
            store.ProtectionFromCardType.Clear();
            store.HexproofFrom.Clear();
        }
    }
}
