using System.Collections.Immutable;
using Majik.Core.Counters;

namespace Majik.Core.Cards;

/// <summary>
/// CR 110.5 / 400.7 — everything that belongs to one object on the battlefield
/// and not to the card: the permanent part of the card's
/// <see cref="ObjectState"/>, replaced with it on every zone change, so a member
/// added here is reset without being listed anywhere. The one that left the
/// battlefield is kept in that object's <see cref="ObjectSnapshot"/> (CR 603.10a,
/// 608.2h): "dies" and "leaves the battlefield" abilities, and effects that ask
/// about the object that left, read it there.
/// </summary>
public sealed class PermanentState
{
    /// <param name="owner">The permanent whose state this is; null for the empty
    /// state of an object that was never one.</param>
    internal PermanentState(Permanent? owner)
    {
        BelongsTo(owner);
    }

    /// <summary>
    /// CR 110.5, 122, 400.7 — nothing has happened to the object that would tell
    /// it from another of its kind, apart from being tapped or summoning sick.
    /// A mana payment exchanges two equal tokens only then. A new member of this
    /// class is asked about here or is listed in ExchangeableTokenStateTests.
    /// The upkeep it came under control in is left out: only echo reads that, and
    /// a token with a trigger is never exchanged (CR 702.30a).
    /// </summary>
    internal bool IsUnmarked => Counters.All.Count == 0 && ReturnsOnDeparture is null or { Count: 0 }
        && UntapCount == 0 && ControlChangeCount == 0 && PastControllers is null
        && !IsFaceDown && !IsManifested && !IsFlipped && UnlockedDoorBits == 0 && BattleProtectorId is null && !IsSolved && _rareStatus is null
        && FaceDownId is null && Host is null && EnchantOnly is null && PlayerHost is null
        && AttachmentList.Count == 0 && _asItEnded is null
        && MarkedDamage == 0 && !DealtDeathtouchDamage && !WasDealtDamageThisTurn && RegenerationShields == 0
        && !LoyaltyAbilityActivatedThisTurn && !ExertedThisTurn && LoyaltyBody is null
        && !EvokeWasPaid && !BlitzWasPaid && !IsMonstrous && !IsRenowned && Power is null && Toughness is null;

    // CR 613 — counter mutations gate layered effects; invalidate the
    // memoization cache whenever the bag changes.
    private void BelongsTo(Permanent? owner)
    {
        Counters.InvalidateCharacteristics = kind => owner?.ActiveEffects?.CountersChanged(kind);
        // CR 613.7c — its counters are stamped by its game's authority.
        Counters.Stamps = () => Majik.Core.Game.TimestampAuthority.For(owner);
    }

    /// <summary>CR 610.3 - second one-shot effects created when a card was exiled
    /// until this object leaves the battlefield.</summary>
    internal List<Primitives.DepartureHold>? ReturnsOnDeparture { get; set; }

    /// <summary>CR 122 — the counters on it.</summary>
    public CounterCollection Counters { get; private set; } = new();

    /// <summary>CR 110.5 — tapped or untapped.</summary>
    public bool IsTapped { get; internal set; }

    // Simulation and rollback copy both counters with the object's status.
    internal int UntapCount { get; set; }
    internal int ControlChangeCount { get; set; }

    // Most permanents need neither history. Hideaway uses the array alone. Echo games can add
    // an acquisition serial to the same slot, without growing every object and every snapshot.
    private object? _controlHistory;
    // Its arrays are replaced, never written to. Copies of the game share the serials.
    private sealed class ControlHistory(Players.Player[]? previous, Players.Player[] acquirers, int[] serials)
    {
        public Players.Player[]? Previous { get; } = previous;
        public Players.Player[] Acquirers { get; } = acquirers;
        public int[] Serials { get; } = serials;
    }

    // CR 702.30a, 707.10. A copied firing can ask about a former controller. Zero is implicit before a
    // seat's first upkeep. The current controller and the previous ones tell that apart from no acquisition.
    internal int? ControlAcquiredAtUpkeep(Players.Player player, Players.Player? currentController)
    {
        if (_controlHistory is ControlHistory history && Array.IndexOf(history.Acquirers, player) is >= 0 and var at)
            return history.Serials[at];
        return ReferenceEquals(player, currentController) || PastControllers?.Contains(player) == true ? 0 : null;
    }

    internal void RecordControlAcquisition(Players.Player player) =>
        RecordControlHistory(PastControllers, player);

    /// <summary>CR 702.75a. The players who controlled this object and lost control of it, whether or not they have it
    /// back; null when its controller never changed. With its controller, every player who "has controlled" it.
    /// The array is replaced, never written to: rollback copies share it.</summary>
    internal Players.Player[]? PastControllers => _controlHistory is ControlHistory history
        ? history.Previous : _controlHistory as Players.Player[];

    private void RecordControlHistory(Players.Player[]? previous, Players.Player? acquiring)
    {
        var history = _controlHistory as ControlHistory;
        var (acquirers, serials) = (history?.Acquirers, history?.Serials);
        if (acquiring is { UpkeepSerial: > 0 and var serial } player)
        {
            var at = acquirers is null ? -1 : Array.IndexOf(acquirers, player);
            if (at < 0) (acquirers, serials) = ([.. acquirers ?? [], player], [.. serials ?? [], serial]);
            else serials = [.. serials![..at], serial, .. serials[(at + 1)..]];
        }
        _controlHistory = acquirers is null ? previous : new ControlHistory(previous, acquirers, serials!);
    }

    internal void ControlWasLostBy(Players.Player player, Players.Player? acquiring)
    {
        var previous = PastControllers;
        if (previous is null) previous = [player];
        else if (Array.IndexOf(previous, player) < 0) previous = [.. previous, player];
        RecordControlHistory(previous, acquiring);
    }

    /// <summary>The players of a copied game that stand for those of <paramref name="source"/>; a copy without one of
    /// them (a smaller simulation) has no seat that could look.</summary>
    internal void RelinkPastControllers(PermanentState source, IReadOnlyDictionary<Players.Player, Players.Player> players)
    {
        var previous = source.PastControllers?.Where(players.ContainsKey).Select(player => players[player]).ToArray();
        _controlHistory = previous;
        if (source._controlHistory is not ControlHistory history) return;
        var acquirers = history.Acquirers;
        var serials = history.Serials;
        if (!Array.TrueForAll(acquirers, players.ContainsKey))
        {
            serials = [.. serials.Where((_, at) => players.ContainsKey(acquirers[at]))];
            acquirers = Array.FindAll(acquirers, players.ContainsKey);
        }
        _controlHistory = new ControlHistory(previous, Array.ConvertAll(acquirers, player => players[player]), serials);
    }

    /// <summary>CR 708 — face down.</summary>
    public bool IsFaceDown { get; internal set; }

    internal bool IsFlipped { get; set; }
    /// <summary>CR 701.40b, 701.58 — face down because it was manifested or cloaked, which is what lets its
    /// controller turn a creature card face up for its mana cost. Set only while <see cref="IsFaceDown"/> is.</summary>
    internal bool IsManifested { get; set; }
    // Only the front and back bits are used. Keep room for the lazy goad
    // reference without growing every permanent and payment snapshot.
    private byte _unlockedDoorBits;
    internal int UnlockedDoorBits
    {
        get => _unlockedDoorBits;
        set => _unlockedDoorBits = checked((byte)value);
    }
    internal Guid? BattleProtectorId { get; set; }

    /// <summary>CR 720.3b — the solved designation: not an ability and no copiable value.</summary>
    internal bool IsSolved { get; set; }

    /// <summary>CR 701.15 — resolved goads in this game's original seat order.</summary>
    private RareStatus? _rareStatus;
    internal uint OrdinaryGoaders
    {
        get => _rareStatus?.Ordinary ?? 0;
        set => _rareStatus = (_rareStatus ?? RareStatus.Empty) with { Ordinary = value };
    }

    // Both rest-of-game and conditional designations use this mask. Only the
    // conditional ones carry a binding that can end before the object leaves.
    internal uint LastingGoaders
    {
        get => _rareStatus?.Lasting ?? 0;
        set => _rareStatus = (_rareStatus ?? RareStatus.Empty) with { Lasting = value };
    }
    internal ImmutableArray<ConditionalGoad> ConditionalGoads
    {
        get => _rareStatus?.Conditions ?? [];
        set => _rareStatus = (_rareStatus ?? RareStatus.Empty) with { Conditions = value };
    }

    // CR 701.60b. This designation belongs to the permanent incarnation.
    internal bool IsSuspected
    {
        get => _rareStatus?.Suspected == true;
        set
        {
            var existing = _rareStatus ?? RareStatus.Empty;
            _rareStatus = !value && existing is { Ordinary: 0, Lasting: 0, Conditions.IsEmpty: true } and not Phased
                ? null : existing with { Suspected = value };
        }
    }

    // CR 110.5, 502.1, 702.26a, g-h. The optional status stores the return seat
    // and the direct root, if this object phased out indirectly. Neither ID
    // holds a reference into the live game when the state is copied.
    internal bool IsPhasedOut => _rareStatus is Phased;
    internal PhasedStatus? Phasing => (_rareStatus as Phased)?.Status;

    internal ObjectSnapshot? PhaseOutSnapshot => (_rareStatus as Phased)?.Snapshot;

    internal IReadOnlyList<TrackedObject>? PhasedCompanions => (_rareStatus as Phased)?.Companions;

    internal void SetPhasing(PhasedStatus? status, ObjectSnapshot? snapshot, IReadOnlyList<TrackedObject>? companions)
    {
        var existing = _rareStatus ?? RareStatus.Empty;
        _rareStatus = status is { } phase
            ? new Phased(existing.Ordinary, existing.Lasting, existing.Conditions, phase, snapshot!, companions) { Suspected = existing.Suspected }
            : existing is { Ordinary: 0, Lasting: 0, Conditions.IsEmpty: true, Suspected: false }
                ? null
                : new RareStatus(existing.Ordinary, existing.Lasting, existing.Conditions) { Suspected = existing.Suspected };
    }

    // Share immutable state with rollback snapshots. The optional phasing data
    // does not increase the size of a permanent or of the existing goad record.
    private record RareStatus(uint Ordinary, uint Lasting, ImmutableArray<ConditionalGoad> Conditions)
    {
        internal static readonly RareStatus Empty = new(0, 0, []);
        internal bool Suspected { get; init; }
    }

    private sealed record Phased(uint Ordinary, uint Lasting, ImmutableArray<ConditionalGoad> Conditions,
        PhasedStatus Status, ObjectSnapshot Snapshot, IReadOnlyList<TrackedObject>? Companions)
        : RareStatus(Ordinary, Lasting, Conditions);

    /// <summary>See <see cref="Card.FaceDownId"/>. Set exactly while
    /// <see cref="IsFaceDown"/> is.</summary>
    internal Guid? FaceDownId { get; set; }

    /// <summary>CR 301.5 / 303.4 — the object it is attached to: that object,
    /// never a later one of the same card (CR 400.7).</summary>
    internal TrackedObject? Host { get; set; }
    internal TrackedObject? EnchantOnly { get; set; }
    internal Players.Player? PlayerHost { get; set; }

    /// <summary>Rule 303.4. An Aura can enchant a player or a card outside the battlefield.</summary>
    public object? Enchanted
    {
        get
        {
            if (_asItEnded is { } ended) return ended.Host;
            var host = RetainedEnchanted;
            return host is null or Permanent { IsPhasedOut: true } || Phasing is not null ? null : host;
        }
    }

    internal object? RetainedEnchanted => (object?)PlayerHost ?? Host?.Current;

    /// <summary>
    /// CR 301.5 / 303.4 — what it is attached to. Null once that object has
    /// left the battlefield: nothing takes the link off by hand, it names an
    /// object that is gone, and state-based actions deal with the Aura,
    /// Equipment or Fortification (CR 704.5m, 704.5n). For an object that has
    /// ended, what it was attached to as it last existed (CR 608.2h).
    /// </summary>
    public Permanent? AttachedTo => Enchanted as Permanent;

    // Each names the attached object, so one that has left is not attached.
    internal List<TrackedObject> AttachmentList { get; private set; } = new();

    /// <summary>The permanents attached to it; for an object that has ended,
    /// the ones attached as it last existed (CR 608.2h).</summary>
    public IReadOnlyList<Permanent> Attachments => _asItEnded is { } ended ? ended.Attachments
        : AttachmentList.Count == 0 || Phasing is not null ? [] : ReadAttachments(includePhased: false);

    internal IReadOnlyList<Permanent> RetainedAttachments => ReadAttachments(includePhased: true);

    private IReadOnlyList<Permanent> ReadAttachments(bool includePhased)
    {
        if (AttachmentList.Count == 0) return [];
        var attached = new List<Permanent>(AttachmentList.Count);
        foreach (var each in AttachmentList)
            if (each.Current is Permanent still && (includePhased || !still.IsPhasedOut)) attached.Add(still);
        return attached;
    }

    // CR 603.10a — the links of an object that has ended, as they were when it
    // ended: its last known information does not change with what happens to
    // the other objects afterwards.
    private (object? Host, ObjectRef? HostRef, IReadOnlyList<Permanent> Attachments)? _asItEnded;

    // CR 400.7: the returned card is a new object, even if this link remembers the old host.
    internal Permanent? CurrentHost => _asItEnded is { } ended
        ? ended.Host is Permanent { IsPresentOnBattlefield: true } host && host.Ref == ended.HostRef ? host : null
        : AttachedTo is { IsPresentOnBattlefield: true } current ? current : null;

    /// <summary>CR 608.2h. The host this departed attachment had, as that object last existed; null while the host remains.</summary>
    internal ObjectSnapshot? DepartedHost =>
        CurrentHost is null && _asItEnded is { Host: Permanent host, HostRef: { } named } ? ObjectViews.LastSeen(host, named) : null;

    internal (object? Host, ObjectRef? HostRef, IReadOnlyList<Permanent> Attachments) ReadDepartureLinks() =>
        (Enchanted, AttachedTo?.Ref, Attachments);

    internal void EndLinks((object? Host, ObjectRef? HostRef, IReadOnlyList<Permanent> Attachments)? held)
    {
        _asItEnded = held ?? ReadDepartureLinks();
        // Last known information keeps the goader mask (CR 608.2h). The
        // departed object no longer holds live duration bindings.
        if (!ConditionalGoads.IsEmpty) ConditionalGoads = [];
    }

    /// <summary>What it names as attached to it no longer is one (the object
    /// left, or was attached elsewhere).</summary>
    internal void ForgetAttachment(Permanent attached) =>
        AttachmentList.RemoveAll(a => ReferenceEquals(a.Card, attached));

    /// <summary>CR 120.6 — damage marked on it.</summary>
    public int MarkedDamage { get; internal set; }

    /// <summary>CR 704.5h — it was dealt damage by a source with deathtouch.</summary>
    public bool DealtDeathtouchDamage { get; internal set; }

    /// <summary>CR 120.3 — it was dealt damage this turn.</summary>
    public bool WasDealtDamageThisTurn { get; internal set; }

    internal bool HasSummoningSickness { get; set; } = true;

    internal int RegenerationShields { get; set; }

    internal bool LoyaltyAbilityActivatedThisTurn { get; set; }

    /// <summary>See <see cref="Permanent.ExertedThisTurn"/>.</summary>
    internal bool ExertedThisTurn { get; set; }

    /// <summary>CR 711 — the printed loyalty of the planeswalker face or copied
    /// card a non-planeswalker permanent has.</summary>
    internal int? LoyaltyBody { get; set; }

    /// <summary>CR 702.74a — its evoke cost was paid.</summary>
    public bool EvokeWasPaid { get; internal set; }

    /// <summary>CR 702.152a — its blitz cost was paid.</summary>
    public bool BlitzWasPaid { get; internal set; }

    /// <summary>CR 701.37b — this battlefield object has become monstrous.</summary>
    public bool IsMonstrous { get; internal set; }

    /// <summary>CR 702.112b — the battlefield object has become renowned.</summary>
    public bool IsRenowned { get; internal set; }

    /// <summary>Its power as it last existed on the battlefield (CR 608.2h).
    /// Set as it leaves; null while it is there, and for a noncreature.</summary>
    public int? Power { get; internal set; }

    /// <summary>Toughness companion to <see cref="Power"/>.</summary>
    public int? Toughness { get; internal set; }


    /// <summary>A copy for a simulated game. The attachment links are re-made
    /// against the copied cards (<see cref="Permanent.RelinkReferences"/>).</summary>
    internal PermanentState CopyFor(Permanent? owner)
    {
        var copy = (PermanentState)MemberwiseClone();
        copy.Counters = Counters.Copy();
        copy.BelongsTo(owner);
        copy.Host = null;
        copy.AttachmentList = new();
        // Ability objects of the live game's triggers: a copy of the game keeps none.
        return copy;
    }

    /// <summary>A copy for the same permanent in the same game: every link stays.</summary>
    internal PermanentState CopyInPlace(Permanent owner)
    {
        var copy = (PermanentState)MemberwiseClone();
        copy.Counters = Counters.Copy();
        copy.BelongsTo(owner);
        copy.AttachmentList = [.. AttachmentList];
        return copy;
    }

    // Some indirect members may have left with their owners (CR 702.26k). Surviving
    // companions are named by their old identities, without holding live cards in the fork.
    internal void RelinkPhasedCompanions(IReadOnlyDictionary<Guid, ICard> cards)
    {
        if (_rareStatus is not Phased { Companions: { } companions } phased) return;
        var copies = new List<TrackedObject>(companions.Count);
        foreach (var companion in companions)
            if (companion.Current is Card current && cards.TryGetValue(current.InstanceId, out var copy))
                copies.Add(companion.CopyFor((Card)copy));
        _rareStatus = phased with { Companions = copies };
    }

    /// <summary>Point this copy's links at the copied cards for what
    /// <paramref name="source"/> was linked to.</summary>
    internal void RelinkFrom(PermanentState source, Func<Card, Card> copyOf, IReadOnlyDictionary<Players.Player, Players.Player> players)
    {
        Host = source.Host?.CopyFor(copyOf);
        EnchantOnly = source.EnchantOnly?.CopyFor(copyOf);
        PlayerHost = source.PlayerHost is { } seat ? players[seat] : null;
        RelinkPastControllers(source, players);
        foreach (var attached in source.AttachmentList) AttachmentList.Add(attached.CopyFor(copyOf));
        if (source._asItEnded is { } ended)
        {
            _asItEnded = (
                ended.Host switch { Card host => copyOf(host), Players.Player player => players.GetValueOrDefault(player), _ => null },
                ended.HostRef,
                ended.Attachments.Select(a => (Permanent)copyOf(a)).ToList());
        }
    }
}

internal readonly record struct ConditionalGoad(int Seat, Effects.BoundDuration Duration);

internal readonly record struct PhasedStatus(Guid ReturnControllerId, ObjectRef? IndirectRoot = null);
