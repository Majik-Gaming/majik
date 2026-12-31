using System.Runtime.CompilerServices;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 701.20 (reveal) / CR 400.2 (the hand is a hidden zone): who may currently see a card
/// in its owner's hand.
/// <para>
/// A reveal shows the card to every player. A "look at" shows it to one
/// player only. Either lasts while the revealing effect or cost is
/// being carried out, so the caller disposes the grant when the effect
/// finishes, unless the card says it stays revealed (<see cref="KeepRevealed"/>).
/// It always ends when the card leaves the hand: the card becomes a new
/// object (CR 400.7) with its own grants.
/// </para>
/// <para>
/// The state sent to each client reads <see cref="IsVisibleTo"/> and
/// <see cref="IsSeenByAnotherPlayer"/>. Grants are kept per card and die
/// with the card object.
/// </para>
/// </summary>
public static class HandReveals
{
    // External ICard implementations have no engine object state or simulated copy.
    internal static readonly ConditionalWeakTable<ICard, List<HiddenZoneReveals.Grant>> Lists = new();

    /// <summary>Reveal <paramref name="cards"/> to every player until the
    /// returned scope is disposed (or each card leaves its hand).</summary>
    public static IDisposable RevealToAll(IEnumerable<ICard> cards) => HiddenZoneReveals.Show(cards, ZoneType.Hand);

    // CR 103.6b. A game copied between opening actions has its own turn boundary and no original scope to dispose.
    internal static IDisposable ShowUntilFirstTurn(ICard card) =>
        HiddenZoneReveals.Show([card], ZoneType.Hand, openingHand: true);

    // CR 701.20a — the proposal and committed spell share the same reveal identity.
    internal static void RevealForCast(ICard card, CastReveal cast) =>
        HiddenZoneReveals.Show([card], ZoneType.Hand, cast: cast);

    // CR 701.20a. Grant sight before publishing so observers see only this hand card.
    internal static void ShowPayment(Player player, Card card, ICard? castSpell, string reason)
    {
        var game = player.Game;
        using var showing = RevealToAll([card]);
        if (castSpell is not null && game?.Services.Stack.FindCast(castSpell) is { } cast)
            RevealForCast(card, cast.RevealIdentity());
        else
            HiddenZoneReveals.DuringInstruction(card, ZoneType.Hand, player);
        game?.Services.EventBus.Publish(new CardRevealedEvent(card, player, ZoneType.Hand, castSpell?.Name ?? reason));
    }

    /// <summary>Let <paramref name="viewer"/> look at <paramref name="cards"/>
    /// until the returned scope is disposed (or each card leaves
    /// its hand). No other player sees them.</summary>
    public static IDisposable ShowTo(Player viewer, IEnumerable<ICard> cards)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        return HiddenZoneReveals.Show(cards, ZoneType.Hand, [viewer]);
    }

    /// <summary>A card whose text keeps it revealed: revealed to every player
    /// until it leaves the hand.</summary>
    public static void KeepRevealed(ICard card) => HiddenZoneReveals.Show([card], ZoneType.Hand);

    /// <summary>True when <paramref name="viewer"/> may see <paramref name="card"/>
    /// in its owner's hand: the owner always may; another player only under a
    /// live reveal or look that includes them.</summary>
    public static bool IsVisibleTo(ICard card, Player viewer)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(viewer);
        if (ReferenceEquals(card.Owner, viewer)) return true;
        return card.Zone == ZoneType.Hand && HiddenZoneReveals.GrantsSight(card, viewer);
    }

    /// <summary>True when a player other than the owner can currently see
    /// <paramref name="card"/> in its owner's hand.</summary>
    public static bool IsSeenByAnotherPlayer(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card.Zone == ZoneType.Hand && HiddenZoneReveals.SeenByAnother(card);
    }
}

/// <summary>CR 701.20. A scoped reveal or private look follows the object in its original zone.</summary>
internal static class HiddenZoneReveals
{
    internal class Grant(ZoneType zone, IReadOnlyCollection<Player>? viewers, Guid? resolving, CastReveal? cast = null, bool openingHand = false)
    {
        internal bool KnownAfterDraw => this is DrawKnownGrant;
        internal bool IsKnownLibraryOrder => this is LibraryOrderGrant;
        public IReadOnlyCollection<Player>? Viewers => viewers; // null shows the card to every player
        public bool Live(ICard card) => card.Zone == zone
            && (!openingHand || card.Owner is { IsInGame: true, Game.TurnNumber: 0 })
            && (resolving is null || card.Owner?.Game?.Services.Stack.CurrentlyResolvingEntryId == resolving)
            && (cast is null || card.Owner?.Game?.Services.Stack.HoldsCast(cast) == true);
        public Grant ForCopy(IReadOnlyDictionary<Player, Player> players) =>
            CopyWith(viewers?.Where(players.ContainsKey).Select(p => players[p]).ToArray());

        private Grant CopyWith(IReadOnlyCollection<Player>? copies) => IsKnownLibraryOrder
            ? new LibraryOrderGrant(copies) : NewGrant(zone, copies, resolving, cast, KnownAfterDraw, openingHand);
    }

    private sealed class DrawKnownGrant(ZoneType zone, IReadOnlyCollection<Player>? viewers, Guid? resolving, CastReveal? cast)
        : Grant(zone, viewers, resolving, cast);

    private sealed class LibraryOrderGrant(IReadOnlyCollection<Player>? viewers)
        : Grant(ZoneType.Library, viewers, null);

    private static Grant NewGrant(ZoneType zone, IReadOnlyCollection<Player>? viewers, Guid? resolving, CastReveal? cast,
        bool knownAfterDraw, bool openingHand) => knownAfterDraw
        ? new DrawKnownGrant(zone, viewers, resolving, cast) : new Grant(zone, viewers, resolving, cast, openingHand);

    // One grant per instruction. Another reveal of the same physical card (CR 701.20c)
    // cannot restore a choice from an earlier object (CR 400.7, 701.20d).
    internal sealed class Scope(Grant grant, List<List<Grant>> added) : IDisposable
    {
        internal bool Shows(ICard card)
        {
            if (Read(card) is not { } grants) return false;
            lock (grants) return grants.Contains(grant) && grant.Live(card);
        }

        public void Dispose()
        {
            foreach (var list in added)
                lock (list) list.Remove(grant);
        }
    }

    private static List<Grant>? Read(ICard card) => card is Card concrete ? concrete.Reveals
        : HandReveals.Lists.TryGetValue(card, out var grants) ? grants : null;

    internal static Scope Show(IEnumerable<ICard> cards, ZoneType zone, IReadOnlyCollection<Player>? viewers = null, Guid? resolving = null, CastReveal? cast = null, bool knownAfterDraw = false, bool openingHand = false)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var grant = NewGrant(zone, viewers, resolving, cast, knownAfterDraw, openingHand);
        var added = new List<List<Grant>>();
        foreach (var card in cards)
        {
            if (card.Zone != zone) continue;
            var list = card is Card concrete ? concrete.RevealsToWrite : HandReveals.Lists.GetOrCreateValue(card);
            lock (list)
            {
                list.RemoveAll(g => !g.Live(card));
                list.Add(grant);
            }
            added.Add(list);
        }
        return new Scope(grant, added);
    }

    // Known to the player who saw this order, until these library objects change.
    internal static void RememberLibraryOrder(IReadOnlyList<ICard> cards, Player viewer)
    {
        LibraryOrderGrant? grant = null;
        foreach (var card in cards)
        {
            if (card.Zone != ZoneType.Library) continue;
            var list = card is Card concrete ? concrete.RevealsToWrite : HandReveals.Lists.GetOrCreateValue(card);
            lock (list)
            {
                if (list.Exists(existing => existing.IsKnownLibraryOrder && existing.Viewers!.Contains(viewer))) continue;
                list.Add(grant ??= new LibraryOrderGrant([viewer]));
            }
        }
    }

    internal static bool KnowsLibraryOrder(ICard card, Player viewer)
    {
        if (!viewer.IsInGame || Read(card) is not { } grants) return false;
        lock (grants)
            foreach (var grant in grants)
                if (grant.IsKnownLibraryOrder && grant.Live(card) && grant.Viewers!.Contains(viewer)) return true;
        return false;
    }

    // A search or look may return the cards to its caller before the caller moves
    // them. The same stack entry owns the rest of that instruction.
    internal static void DuringInstruction(ICard card, ZoneType zone, Player owner, IReadOnlyList<Player>? viewers = null)
    {
        if (owner.Game?.Services.Stack.CurrentlyResolvingEntryId is { } entry)
            Show([card], zone, viewers, resolving: entry);
    }

    internal static bool HasGrants(ICard card) => Read(card) is { Count: > 0 };

    // A grant tied to a completed instruction can still be in the list (CR 701.20a).
    internal static bool HasLiveGrant(ICard card)
    {
        if (Read(card) is not { Count: > 0 } grants) return false;
        lock (grants)
            foreach (var grant in grants)
                if (grant.Live(card)) return true;
        return false;
    }

    internal static bool GrantsSight(ICard card, Player viewer)
    {
        if (Read(card) is not { } grants) return false;
        lock (grants)
            foreach (var grant in grants)
                if (grant.Live(card)
                    && (grant.Viewers is null || viewer.IsInGame && grant.Viewers.Contains(viewer))) return true;
        return false;
    }

    internal static bool IsPubliclyRevealed(ICard card)
    {
        if (Read(card) is not { } grants) return false;
        lock (grants)
            foreach (var grant in grants)
                if (grant.Viewers is null && grant.Live(card)) return true;
        return false;
    }

    internal static bool SeenByAnother(ICard card)
    {
        if (Read(card) is not { } grants) return false;
        lock (grants)
            return grants.Any(g => g.Live(card) && (g.Viewers is null || g.Viewers.Any(v => v.IsInGame && v != card.Owner)));
    }

    internal static bool WasShownForDraw(ICard card)
    {
        if (Read(card) is not { Count: > 0 } grants) return false;
        lock (grants)
            foreach (var grant in grants)
                if (grant.KnownAfterDraw && grant.Live(card)) return true;
        return false;
    }
}
