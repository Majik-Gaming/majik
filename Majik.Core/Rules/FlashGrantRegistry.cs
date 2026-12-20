using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Rules;

/// <summary>
/// CR 117.1 / 702.8 / 113.3c — per-game registry for "this card has
/// flash" grants imposed by other game objects (e.g. Sigarda's Aid:
/// "Equipment and Auras you control have flash.").
///
/// Unlike <see cref="CastingRestrictions"/>, which gates a player into
/// sorcery speed, this registry whitelists *cards* into instant speed
/// regardless of which zone they currently occupy. A typical caller is
/// a static-ability lifecycle that registers a predicate while its
/// source is on the battlefield (Sigarda's Aid → "card is owned/controlled
/// by Sigarda's controller and is an Equipment or Aura").
///
/// Grants are tracked per source-token so multiple sources can stack
/// without trampling each other; a card is flash-granted iff at least
/// one registered predicate matches it. <see cref="TimingRules.CanCastAtInstantSpeed"/>
/// consults this store after the printed
/// Instant/Flash check.
///
/// Tests that mutate the registry should call <see cref="Clear"/> in a
/// fixture/dispose path to avoid leakage across cases.
/// </summary>
public static class FlashGrantRegistry
{
    /// <summary>Per-game store: the token-keyed grant list and its lock.</summary>
    public sealed class Store
    {
        internal readonly List<Grant> Grants = new();
        internal readonly object Gate = new();

        /// <summary>#5824 — a copy of the game has the same grants (CR 702.8a).</summary>
        internal void CarryInto(Store copy, SimRebinder rebinder)
        {
            lock (Gate)
                foreach (var grant in Grants)
                    copy.Grants.Add(new Grant(rebinder.Bound(grant.Token),
                        grant.CardOnly is { } cardOnly ? rebinder.Bound(cardOnly) : null,
                        grant.ByCaster is { } byCaster ? rebinder.Bound(byCaster) : null));
        }
    }

    internal readonly record struct Grant(object Token, Func<ICard, bool>? CardOnly, Func<ICard, Player, bool>? ByCaster)
    {
        internal bool Matches(ICard card, Player? caster) =>
            CardOnly?.Invoke(card) ?? (caster is not null && ByCaster?.Invoke(card, caster) == true);
    }

    private static readonly AmbientRegistryStore<Store> _ambient = new();

    private static Store Current => _ambient.Current;

    /// <summary>Install a fresh per-game store. See <see cref="Majik.Core.Game.GameRegistries"/>.</summary>
    public static IDisposable PushScope() => _ambient.Push(new Store());

    /// <summary>Install a game's own store (<see cref="Majik.Core.Game.GameRegistries"/>).</summary>
    internal static IDisposable PushScope(Store store) => _ambient.Push(store);

    /// <summary>
    /// Register a flash-grant predicate keyed by <paramref name="token"/>.
    /// Idempotent for the same token — re-registering replaces the prior
    /// predicate so the latest one wins (mirrors the pattern Sigarda's Aid
    /// re-flickers would expect).
    /// </summary>
    public static void AddGrant(object token, Func<ICard, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(predicate);
        AddGrant(new Grant(token, predicate, null));
    }

    // CR 109.5, 601.3: a player may cast qualifying spells as though they had flash, including cards they do not own.
    internal static void AddGrant(object token, Func<ICard, Player, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(predicate);
        AddGrant(new Grant(token, null, predicate));
    }

    private static void AddGrant(Grant grant)
    {
        var store = Current;
        lock (store.Gate)
        {
            for (int i = 0; i < store.Grants.Count; i++)
            {
                if (ReferenceEquals(store.Grants[i].Token, grant.Token))
                {
                    store.Grants[i] = grant;
                    return;
                }
            }
            store.Grants.Add(grant);
        }
    }

    /// <summary>
    /// CR 117.1, 611.3a, 708.2a — "<paramref name="source"/>'s controller ... have flash" as a
    /// static ability of <paramref name="source"/>: the grant is in force while it is on the
    /// battlefield face up, and the card owns that lifetime
    /// (<see cref="Majik.Core.Cards.BattlefieldRegistrations"/>), so the store holds nothing
    /// while it is anywhere else.
    /// </summary>
    internal static void WhileOnBattlefield(Majik.Core.Cards.Card source, Func<ICard, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(predicate);
        source.AddBattlefieldRegistration(() =>
        {
            var token = new object();
            AddGrant(token, card => ReferenceEquals(card.Owner, source.Controller) && predicate(card));
            return () => RemoveGrant(token);
        });
    }

    /// <summary>
    /// Remove the flash-grant registered under <paramref name="token"/>.
    /// Used when a source permanent leaves the battlefield. Idempotent
    /// (no-op if the token isn't registered).
    /// </summary>
    public static void RemoveGrant(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.Grants.RemoveAll(g => ReferenceEquals(g.Token, token));
        }
    }

    /// <summary>
    /// True if at least one registered predicate matches the given card —
    /// i.e. the card currently has flash via an external grant. Returns
    /// false for null input.
    /// </summary>
    public static bool HasGrantedFlash(ICard card) => HasGrantedFlash(card, card?.Controller ?? card?.Owner);

    internal static bool HasGrantedFlash(ICard? card, Player? caster)
    {
        if (card == null) return false;
        var store = Current;
        lock (store.Gate)
        {
            foreach (var grant in store.Grants)
            {
                bool match;
                try { match = grant.Matches(card, caster); }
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
