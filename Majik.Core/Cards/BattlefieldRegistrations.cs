using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// What a card puts into the game's services while it is in an ability's
/// functioning zone (CR 113.6b). The battlefield is the usual zone for
/// a static ability's continuous effect (CR 611.3a), a
/// replacement effect that applies while it is in play (CR 614), a rules
/// restriction (Teferi's sorcery-speed casting, CR 307.1 / 117.1a).
///
/// The card owns the lifetime. <see cref="Card.Zone"/> is the one place every
/// zone move goes through (ZoneService and every direct move set it), so the
/// registrations are made when the card enters their zone and undone when it
/// leaves, whatever moved it. A card that comes back is a new object (CR 400.7)
/// and registers afresh. A control change (CR 108.4, 110.2) remakes battlefield
/// registrations so they bind to the new controller.
///
/// <para>Turned face down (CR 708.2, 708.2a), a permanent has no abilities of its
/// own, so every registration it printed is undone, and made again as it is
/// turned face up (CR 708.8): what a face-down permanent holds in the game's
/// services is only what other objects gave it (<see cref="Entry.Given"/>). The
/// card that is a copy is a blank 2/2 too (CR 708.10), so its copied
/// registrations are undone with the others.</para>
/// </summary>
internal sealed class BattlefieldRegistrations
{
    private readonly List<Entry> _entries = new();
    private int _offBattlefieldEntries;

    /// <summary>How many registrations are made right now (guard tests).</summary>
    internal int ActiveCount => _entries.Count(e => e.Zone == ZoneType.Battlefield && e.IsActive);

    internal int Count => _entries.Count(e => e.Zone == ZoneType.Battlefield);

    /// <summary>What was registered, as it was handed in: a copy effect makes the same registrations for the permanent that is the copy (CR 707.2).</summary>
    internal IReadOnlyList<Entry> Made => _entries;

    internal void Remove(Entry entry)
    {
        if (_entries.Remove(entry) && entry.Zone != ZoneType.Battlefield) _offBattlefieldEntries--;
    }

    internal void Add(Card holder, Entry entry, ZoneType zone, int upFace)
    {
        Import(entry);
        if (entry.Zone == zone && entry.IsOnFace(upFace)) entry.Activate(holder);
    }

    /// <summary>Carry a registration as it stands. Its effect, if active, has already been restored.</summary>
    internal void Import(Entry entry)
    {
        _entries.Add(entry);
        if (entry.Zone != ZoneType.Battlefield) _offBattlefieldEntries++;
    }

    internal void OnZoneChanged(Card holder, ZoneType from, ZoneType to, int upFace)
    {
        if (from == to) return;
        if (from == ZoneType.Battlefield || _offBattlefieldEntries != 0)
            foreach (var entry in _entries)
                if (entry.Zone == from) entry.Deactivate();
        if (to == ZoneType.Battlefield || _offBattlefieldEntries != 0) SyncFace(holder, to, upFace);
    }

    internal void SyncFace(Card holder, int upFace) => SyncFace(holder, ZoneType.Battlefield, upFace);

    private void SyncFace(Card holder, ZoneType zone, int upFace)
    {
        foreach (var entry in _entries)
            if (entry.Zone == zone && !entry.IsOnFace(upFace)) entry.Deactivate();
        foreach (var entry in _entries)
            if (entry.Zone == zone && entry.IsOnFace(upFace)) entry.Activate(holder);
    }

    internal void OnControllerChanged(Card holder)
    {
        foreach (var e in _entries)
        {
            if (e.Zone != ZoneType.Battlefield || !e.IsActive) continue;
            e.Deactivate();
            e.Activate(holder);
        }
    }

    internal sealed class Entry(Func<Action> register, int? faceOrdinal = null)
    {
        private Action? _undo;

        public Func<Action> Register { get; } = register;

        public bool IsActive => _undo is not null;
        internal ZoneType Zone { get; init; } = ZoneType.Battlefield;
        internal Definitions.FrameDef? PrintedFrame { get; init; }
        internal int? FaceOrdinal { get; set; } = faceOrdinal;
        internal Permanent? CopiedFlipSource { get; init; }

        /// <summary>
        /// An ability a resolved effect gave this object (CR 611.2), not one it prints or
        /// copies. A face-down permanent has no abilities of its own (CR 708.2a), but keeps
        /// the ones another object gave it.
        /// </summary>
        internal bool Given { get; init; }

        /// <summary>
        /// Whether this registration is in force while face <paramref name="ordinal"/> is up
        /// (-1: the permanent is face down). A printed registration belongs to a face that is
        /// up, so none is made while the permanent is face down (CR 708.2a); one printed on a
        /// single face (<see cref="FaceOrdinal"/>) only while that face is up; one with no
        /// face, while either is.
        /// </summary>
        public bool IsOnFace(int ordinal) => Given || ordinal >= 0 && (FaceOrdinal is null
            || FaceOrdinal == (CopiedFlipSource is { } source ? source.IsFlipped ? 1 : 0 : ordinal));

        internal Effects.CopyGifts? FromCopy { get; set; }

        public void Activate(Card holder)
        {
            // CR 604.1 — what is installed is the holder's own ability; one another object gave it is not.
            using var source = Effects.StandingSource.Of(
                Given || Zone != ZoneType.Battlefield ? null : holder as Permanent);
            if (FromCopy is not { } copy) _undo ??= Register();
            else if (Zone == ZoneType.Battlefield) _undo ??= copy.RegisterOnBattlefield(Register);
        }

        public void Deactivate()
        {
            var undo = _undo;
            _undo = null;
            undo?.Invoke();
        }
    }
}
