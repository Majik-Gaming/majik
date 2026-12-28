using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 603.10a / 608.2h — the last known information of one game, by
/// <see cref="ObjectRef"/>. The Zone setter adds an object as it leaves the
/// battlefield or the stack, or as a permanent card is exiled from a graveyard. As a turn begins, what is neither of that turn nor
/// still referred to is dropped (<see cref="KeepOnly"/>).
/// </summary>
internal class LastKnownStore
{
    private readonly Dictionary<ObjectRef, ObjectSnapshot> _snapshots;

    // Per card, the object that left last, for a caller that names none
    // (UnnamedObjectView).
    private readonly Dictionary<Guid, ObjectSnapshot> _latestPermanent;
    private readonly Dictionary<Guid, ObjectSnapshot> _latestCast;

    internal LastKnownStore() : this(new(), new(), new()) { }

    private LastKnownStore(Dictionary<ObjectRef, ObjectSnapshot> snapshots,
        Dictionary<Guid, ObjectSnapshot> latestPermanent, Dictionary<Guid, ObjectSnapshot> latestCast) =>
        (_snapshots, _latestPermanent, _latestCast) = (snapshots, latestPermanent, latestCast);

    // CR 800.4i. Only a game with a firing that needs a departing player's battlefield adds this store, and only until
    // the firing is gone (Game.ForgetUnreferencedObjects).
    private sealed class WithPlayerBattlefields(LastKnownStore current)
        : LastKnownStore(current._snapshots, current._latestPermanent, current._latestCast)
    {
        internal readonly Dictionary<PlayerRef, CharacteristicsView?> Views = [];
    }

    internal LastKnownStore TrackingBattlefieldOf(PlayerRef player)
    {
        var memory = this as WithPlayerBattlefields ?? new WithPlayerBattlefields(this);
        memory.Views.TryAdd(player, null);
        return memory;
    }

    internal bool TracksAnyBattlefield => this is WithPlayerBattlefields;

    /// <summary>A named player whose last battlefield has not been kept yet. A player leaves once, so the first is the last.</summary>
    internal bool AwaitsBattlefieldOf(PlayerRef player) =>
        this is WithPlayerBattlefields memory && memory.Views.TryGetValue(player, out var kept) && kept is null;

    internal void RecordBattlefieldOf(PlayerRef player, CharacteristicsView view)
    {
        if (AwaitsBattlefieldOf(player)) ((WithPlayerBattlefields)this).Views[player] = view;
    }

    internal LastKnownStore WithoutBattlefields() =>
        this is WithPlayerBattlefields ? new(_snapshots, _latestPermanent, _latestCast) : this;

    internal CharacteristicsView? BattlefieldOf(PlayerRef player) =>
        this is WithPlayerBattlefields memory ? memory.Views.GetValueOrDefault(player) : null;

    public int Count => _snapshots.Count;

    public void Record(ObjectSnapshot snapshot)
    {
        _snapshots[snapshot.Ref] = snapshot;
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

    /// <summary>CR 734.1 — drop what was recorded of the card from
    /// <paramref name="present"/> on: the objects a reversed attempt to cast
    /// made, which never were.</summary>
    public void ForgetFrom(ObjectRef present)
    {
        Drop(r => r.CardId == present.CardId && r.Incarnation >= present.Incarnation);
    }

    // What is left keeps the order it left in, and what leaves next comes after it: a dictionary would give the
    // next record the place of a removed one, and the order would then say that something had been there.
    private void Drop(Func<ObjectRef, bool> dropped)
    {
        var drops = 0;
        foreach (var reference in _snapshots.Keys)
            if (dropped(reference)) drops++;
        if (drops == 0) return;
        var kept = new KeyValuePair<ObjectRef, ObjectSnapshot>[_snapshots.Count - drops];
        var next = 0;
        foreach (var pair in _snapshots)
            if (!dropped(pair.Key)) kept[next++] = pair;
        _snapshots.Clear();
        foreach (var (reference, snapshot) in kept) _snapshots.Add(reference, snapshot);
    }

    /// <summary>CR 734.1 — a reversed attempt to cast left no object behind.</summary>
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
    public LastKnownStore CopyFrom(
        LastKnownStore source,
        Func<Card, Card> copyOf,
        IReadOnlyDictionary<Players.Player, Players.Player> players, Simulation.SimRebinder rebinder)
    {
        var copies = new Dictionary<ObjectSnapshot, ObjectSnapshot>(ReferenceEqualityComparer.Instance);
        foreach (var snapshot in source._snapshots.Values)
        {
            var copy = snapshot.CopyFor(copyOf, players, rebinder);
            copies[snapshot] = copy;
            _snapshots[copy.Ref] = copy;
        }

        Carry(source._latestPermanent, _latestPermanent);
        Carry(source._latestCast, _latestCast);

        if (source is not WithPlayerBattlefields known) return this;
        var memory = this as WithPlayerBattlefields ?? new WithPlayerBattlefields(this);
        foreach (var (player, view) in known.Views)
            memory.Views.Add(player, (CharacteristicsView?)rebinder.Rebind(view));
        return memory;

        void Carry(Dictionary<Guid, ObjectSnapshot> from, Dictionary<Guid, ObjectSnapshot> into)
        {
            foreach (var (cardId, snapshot) in from)
            {
                if (copies.TryGetValue(snapshot, out var copy)) into[cardId] = copy;
            }
        }
    }
}
