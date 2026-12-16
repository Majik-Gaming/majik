using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 603.10a / 608.2h — the last known information of one game, by
/// <see cref="ObjectRef"/>. The Zone setter adds an object as it leaves the
/// battlefield or the stack, or as a permanent card is exiled from a graveyard. As a turn begins, what is neither of that turn nor
/// still referred to is dropped (<see cref="KeepOnly"/>).
/// </summary>
internal sealed class LastKnownStore
{
    private readonly Dictionary<ObjectRef, ObjectSnapshot> _snapshots = new();

    // Per card, the object that left last, for a caller that names none
    // (UnnamedObjectView).
    private readonly Dictionary<Guid, ObjectSnapshot> _latestPermanent = new();
    private readonly Dictionary<Guid, ObjectSnapshot> _latestCast = new();

    // By owner and print, when a card all had seen first went out of sight.
    private Dictionary<(Guid Owner, string Print), OutOfSight>? _outOfSight;

    /// <summary>When cards of one print were first lost sight of (CR 400.2, 401.2, 402.3, 406.3).</summary>
    /// <param name="ToHand">Into the owner's hand: the owner still knows which card it is.</param>
    /// <param name="Away">Into a library, or into exile face down.</param>
    /// <param name="FromHand">From the owner's hand into the library, after one of the print had been in sight. Only
    /// the owner knows.</param>
    internal readonly record struct OutOfSight(Layers.Timestamp? ToHand, Layers.Timestamp? Away, Layers.Timestamp? FromHand)
    {
        /// <summary>When a player first lost sight of one, who owns them or does not.</summary>
        internal Layers.Timestamp? First(bool own) => own
            ? Away is { } away && FromHand is { } shelved ? Earlier(away, shelved) : Away ?? FromHand
            : Away is { } gone && ToHand is { } returned ? Earlier(gone, returned) : Away ?? ToHand;

        private static Layers.Timestamp Earlier(Layers.Timestamp one, Layers.Timestamp other) => other < one ? other : one;
    }

    /// <summary>CR 400.7 — a card of <paramref name="print"/> goes to a zone where it is one of several unseen cards.
    /// A later card of the print may or may not be the same one, and no seat can tell. Never forgotten: what the
    /// first did may have left its mark on the card.</summary>
    internal void NoteOutOfSight(Players.Player owner, string print, ZoneType to, Layers.Timestamp when, bool wasInSight)
    {
        var key = (owner.Id, print);
        var known = _outOfSight is not null && _outOfSight.TryGetValue(key, out var noted) ? noted : default(OutOfSight?);
        if (known is null && !wasInSight) return;
        var before = known ?? default;
        (_outOfSight ??= [])[key] = !wasInSight ? before with { FromHand = before.FromHand ?? when }
            : to == ZoneType.Hand ? before with { ToHand = before.ToHand ?? when }
            : before with { Away = before.Away ?? when };
    }

    /// <summary>When cards of <paramref name="print"/> were first lost sight of; null when none was.</summary>
    internal OutOfSight? LostSightOf(Players.Player owner, string print) =>
        _outOfSight is not null && _outOfSight.TryGetValue((owner.Id, print), out var noted) ? noted : null;

    /// <summary>CR 732.1 — as it was before a move that is taken back.</summary>
    internal void RestoreOutOfSight(Players.Player owner, string print, OutOfSight? before)
    {
        if (before is { } noted) (_outOfSight ??= [])[(owner.Id, print)] = noted;
        else if (_outOfSight?.Remove((owner.Id, print)) == true && _outOfSight.Count == 0) _outOfSight = null;
    }

    public int Count => _snapshots.Count;

    /// <summary>Every record, in the order the objects left.</summary>
    internal IReadOnlyCollection<ObjectSnapshot> All => _snapshots.Values;

    public void Record(ObjectSnapshot snapshot)
    {
        _snapshots[snapshot.Ref] = snapshot;
        NoteLatest(snapshot);
    }

    private void NoteLatest(ObjectSnapshot snapshot)
    {
        if (snapshot.Zone == ZoneType.Battlefield) _latestPermanent[snapshot.Ref.CardId] = snapshot;
        // A permanent spell that resolves is the permanent, which has its cast
        // information itself (CR 400.7d).
        if (snapshot.Zone == ZoneType.Battlefield || (snapshot.Zone == ZoneType.Stack && snapshot.MovedTo != ZoneType.Battlefield))
        {
            _latestCast[snapshot.Ref.CardId] = snapshot;
        }
    }

    internal IReadOnlyDictionary<ObjectRef, ObjectNames>? DepartedNames()
    {
        Dictionary<ObjectRef, ObjectNames>? names = null;
        foreach (var (reference, snapshot) in _snapshots)
            (names ??= new()).Add(reference, snapshot.Names);
        return names;
    }

    public ObjectSnapshot? Of(ObjectRef reference) => _snapshots.GetValueOrDefault(reference);

    public ObjectSnapshot? LatestPermanent(Guid cardId) => _latestPermanent.GetValueOrDefault(cardId);

    public ObjectSnapshot? LatestCast(Guid cardId) => _latestCast.GetValueOrDefault(cardId);

    /// <summary>CR 732.1 — drop what was recorded of the card from
    /// <paramref name="present"/> on: the objects a reversed attempt to cast
    /// made, which never were.</summary>
    public void ForgetFrom(ObjectRef present)
    {
        var made = _snapshots.Keys
            .Where(r => r.CardId == present.CardId && r.Incarnation >= present.Incarnation)
            .ToList();
        if (made.Count > 0) Drop(made.Contains);
    }

    // What is left keeps the order it came in, and what comes next comes after it: a place that becomes free would
    // be taken first.
    private void Drop(Predicate<ObjectRef> dropped)
    {
        var kept = _snapshots.Where(pair => !dropped(pair.Key)).ToArray();
        if (kept.Length == _snapshots.Count) return;
        _snapshots.Clear();
        foreach (var (reference, snapshot) in kept) _snapshots.Add(reference, snapshot);
    }

    /// <summary>CR 732.1 — a reversed attempt to cast left no object behind.</summary>
    public void RestoreLatestCast(Guid cardId, ObjectSnapshot? latest)
    {
        if (latest is null) _latestCast.Remove(cardId);
        else _latestCast[cardId] = latest;
    }

    /// <summary>Drop every record whose object is not in <paramref name="held"/>.</summary>
    public void KeepOnly(IReadOnlySet<ObjectRef> held)
    {
        Drop(reference => !held.Contains(reference));
        Forget(_latestPermanent);
        Forget(_latestCast);

        void Forget(Dictionary<Guid, ObjectSnapshot> latest)
        {
            foreach (var (cardId, snapshot) in latest.ToList())
            {
                if (!_snapshots.ContainsKey(snapshot.Ref)) latest.Remove(cardId);
            }
        }
    }

    /// <summary>The records of <paramref name="source"/> for a simulated copy of
    /// its game, each of the copy's own object (<paramref name="copyOf"/>): a
    /// record of an object in no zone (a face-down permanent that died, a token
    /// that has ceased to exist) is of the copy's object for it.</summary>
    public void CopyFrom(
        LastKnownStore source,
        Func<Card, ObjectRef, Card> copyOf,
        IReadOnlyDictionary<Players.Player, Players.Player> players, Simulation.SimRebinder rebinder,
        Simulation.SeatFork? seat = null)
    {
        var copies = new Dictionary<ObjectSnapshot, ObjectSnapshot>(ReferenceEqualityComparer.Instance);
        foreach (var snapshot in source._snapshots.Values)
        {
            if (seat is not null && !Simulation.SeatLives.Knows(snapshot)) continue;
            var copy = snapshot.CopyFor(copyOf, players, rebinder);
            copies[snapshot] = copy;
            _snapshots[copy.Ref] = copy;
        }

        if (source._outOfSight is { } outOfSight)
            foreach (var ((owner, print), noted) in outOfSight)
            {
                var copy = players.First(pair => pair.Key.Id == owner).Value;
                (_outOfSight ??= [])[(copy.Id, print)] = seat is null || copy == seat.Viewer ? noted : noted with { FromHand = null };
            }

        Carry(source._latestPermanent, _latestPermanent);
        Carry(source._latestCast, _latestCast);

        void Carry(Dictionary<Guid, ObjectSnapshot> from, Dictionary<Guid, ObjectSnapshot> into)
        {
            foreach (var (cardId, snapshot) in from)
            {
                if (copies.TryGetValue(snapshot, out var copy)) into[cardId] = copy;
            }
        }
    }

    /// <summary>Forget which record is each card's last, until <see cref="Reindex"/>: what is kept for that is a
    /// bare card id, which says two objects are one card.</summary>
    internal void DropIndex()
    {
        _latestPermanent.Clear();
        _latestCast.Clear();
    }

    /// <summary>Find each card's last object again from the records, whose cards have been given other ids.</summary>
    internal void Reindex()
    {
        DropIndex();
        foreach (var snapshot in _snapshots.Values) NoteLatest(snapshot);
    }
}
