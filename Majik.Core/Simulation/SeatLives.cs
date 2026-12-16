using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

/// <summary>
/// CR 400.7 — which objects of a game one seat knows to be the same card. A card that changes zones is a
/// new object. The game still has one <see cref="Card"/> for both and one id with a move count
/// (<see cref="ObjectRef"/>), which says more than a seat has seen: that the Wurmcoil Engine shuffled away
/// last turn is the card manifested now, or the one cast again now.
///
/// <para>A seat follows an object from one zone to the next only where the move itself is seen: onto the
/// battlefield or the stack, into a graveyard, the command zone or exile, or into its own hand. Objects
/// joined by such moves are one <em>thread</em>, named by its first object. An object that went to a
/// library or another player's hand ends its thread, and one the seat cannot identify starts its own. What
/// a thread is follows from public moves only, so it is the same whatever the hidden cards are.</para>
/// </summary>
internal sealed class SeatLives
{
    /// <summary>The object a card of the game is now.</summary>
    /// <param name="Card">The card that is in the zone: the stand-in for a manifested or back-face card.</param>
    /// <param name="Object">What it is.</param>
    /// <param name="Concealed">The seat cannot know its face.</param>
    /// <param name="Hidden">It is an unseen card of a hand or a library: the seat does not know which one.</param>
    internal readonly record struct Now(Card Card, ObjectRef Object, bool Concealed, bool Hidden);

    private readonly Dictionary<Guid, Now> _now = [];
    // Each object the seat saw become the next one, and where it was.
    private readonly Dictionary<ObjectRef, ZoneType> _followed = [];
    // The last record the seat has of each thread, and of each card.
    private readonly Dictionary<ObjectRef, ObjectSnapshot> _lastOfThread = [];
    private readonly Dictionary<Guid, ObjectSnapshot> _lastOfCard = [];
    private readonly Dictionary<ObjectRef, int> _left = [];

    internal SeatLives(IReadOnlyList<Player> players, Player viewer, Predicate<Card> conceals)
    {
        foreach (var player in players)
        foreach (var zone in GameStateCloner.ZoneTypes)
        foreach (Card card in player.Zones.GetZone(zone).CardsView)
        {
            var concealed = conceals(card);
            var hidden = concealed && zone is ZoneType.Hand or ZoneType.Library or ZoneType.Sideboard;
            _now[card.Ref.CardId] = new(card, card.Ref, concealed, hidden);
            if (ZoneService.StandsFor(card) is { } physical && physical.Ref.CardId != card.Ref.CardId)
                _now[physical.Ref.CardId] = new(card, physical.Ref, concealed, hidden);
        }

        foreach (var memory in players.Select(player => player.Memory).Distinct())
        foreach (var past in memory.All)
            if (Knows(past) && (Public(past.MovedTo) || past.MovedTo == ZoneType.Hand && past.Owner == viewer))
                _followed[past.Ref] = past.Zone;
        foreach (var memory in players.Select(player => player.Memory).Distinct())
        foreach (var past in memory.All)
        {
            if (!Knows(past)) continue;
            _left[past.Ref] = _left.Count;
            _lastOfThread[ThreadOf(past.Ref)] = past;
            if (!IsNow(past.Ref)) _lastOfCard[past.Ref.CardId] = past;
        }
    }

    private static bool Public(ZoneType zone) =>
        zone is ZoneType.Battlefield or ZoneType.Stack or ZoneType.Graveyard or ZoneType.Command or ZoneType.Exile;

    /// <summary>Whether every seat knows the card a record is of. A face-down permanent or spell is revealed as
    /// it leaves the battlefield or the stack (CR 708.9), but not as the spell becomes the permanent.</summary>
    internal static bool Knows(ObjectSnapshot past) =>
        past.Zone is ZoneType.Battlefield or ZoneType.Stack or ZoneType.Graveyard
        && !(past.Status.IsFaceDown && past.MovedTo is ZoneType.Battlefield or ZoneType.Stack);

    internal Now? Of(Guid card) => _now.TryGetValue(card, out var now) ? now : null;

    /// <summary>The first object of the thread <paramref name="one"/> belongs to.</summary>
    internal ObjectRef ThreadOf(ObjectRef one)
    {
        // CR 708.5, 406.3 — an object no one can name to the seat is joined to no record that names a card.
        var concealed = _now.TryGetValue(one.CardId, out var now) && now.Concealed ? now.Object.Incarnation : -1;
        while (one.Incarnation > 0 && one.Incarnation != concealed
            && _followed.ContainsKey(one with { Incarnation = one.Incarnation - 1 }))
            one = one with { Incarnation = one.Incarnation - 1 };
        return one;
    }

    /// <summary>Whether the seat knows <paramref name="one"/> to be the card where it is now. A card it sees names
    /// itself as what it was before it was ever seen in what it made as it was built: that is no other object to
    /// the seat.</summary>
    internal bool IsNow(ObjectRef one) =>
        _now.TryGetValue(one.CardId, out var now) && !now.Hidden && ThreadOf(one) is var thread
        && (thread == ThreadOf(now.Object) || !now.Concealed && !_lastOfThread.ContainsKey(thread));

    /// <summary>The place of <paramref name="one"/> among the objects the seat has a record of, in the order they
    /// left.</summary>
    internal int? LeftAs(ObjectRef one) => _left.TryGetValue(one, out var at) ? at : null;

    /// <summary>The last record the seat has of the card <paramref name="one"/> was.</summary>
    internal ObjectSnapshot? LastOf(ObjectRef one) => _lastOfThread.GetValueOrDefault(ThreadOf(one));

    /// <summary>Whether the seat saw <paramref name="card"/>, in a graveyard, be put there from the battlefield.</summary>
    internal bool CameFromTheBattlefield(Card card) =>
        card.Ref is var now && now.Incarnation > ThreadOf(now).Incarnation
        && _followed[now with { Incarnation = now.Incarnation - 1 }] == ZoneType.Battlefield;

    /// <summary>Whether the seat knows <paramref name="now"/> to be a card that was on the battlefield before
    /// (<see cref="Permanent.HasLeftTheBattlefield"/>).</summary>
    internal bool HasLeftTheBattlefield(ObjectRef now)
    {
        for (var first = ThreadOf(now); now.Incarnation > first.Incarnation;)
        {
            now = now with { Incarnation = now.Incarnation - 1 };
            if (_followed[now] == ZoneType.Battlefield) return true;
        }
        return false;
    }

    /// <summary>The last object of the card that the seat does not know to be the card where it is now.</summary>
    internal ObjectRef? LastPast(Guid card) => _lastOfCard.GetValueOrDefault(card)?.Ref;
}
