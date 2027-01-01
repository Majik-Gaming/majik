using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Layers;

/// <summary>
/// What <see cref="LayerEngine.Compute"/> reads besides the effects: every
/// object of the game, in every zone, as it is before any continuous effect,
/// and the players. Data only: it holds no card, player or service of a game,
/// so the same value gives the same view wherever it is computed.
/// </summary>
public sealed class BoardState
{
    private readonly Dictionary<ObjectRef, int> _index;
    private int[][]? _byZone;
    private ILookup<ObjectRef, int>? _attachments;

    public BoardState(IEnumerable<BoardObject> objects, IEnumerable<BoardPlayer> players)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(players);
        Objects = objects.ToImmutableArray();
        Players = players.ToImmutableArray();
        _index = new Dictionary<ObjectRef, int>(Objects.Length);
        for (var i = 0; i < Objects.Length; i++)
        {
            if (!_index.TryAdd(Objects[i].Ref, i))
                throw new ArgumentException($"Object {Objects[i].Ref} is on the board twice (CR 400.1).", nameof(objects));
        }
    }

    /// <summary>Every object, in a fixed order (equal timestamps keep it).</summary>
    public ImmutableArray<BoardObject> Objects { get; }

    public ImmutableArray<BoardPlayer> Players { get; }

    internal ImmutableDictionary<Guid, int>? TeamsByPlayer { get; init; }

    internal bool IsOpposingController(PlayerRef controller, PlayerRef other) =>
        PlayerRef.AreOpposed(controller.Id, other.Id, TeamsByPlayer) && Find(other) is { IsInGame: true };

    /// <summary>CR 102.1 — whose turn it is; null before the first turn.</summary>
    public PlayerRef? ActivePlayer { get; init; }

    /// <summary>CR 205.3m — the creature types, which an object that is no
    /// creature and not kindred cannot have (CR 205.3d).</summary>
    public required ImmutableHashSet<CardSubtype> CreatureTypes { get; init; }

    // Rule 608.2h. Copy the last known names into the view as data.
    internal IReadOnlyDictionary<ObjectRef, ObjectNames>? DepartedNames { get; init; }

    internal bool IsManaProjection { get; init; }

    // CR 614.12. An entrant is a candidate for effects, but has not joined the board their conditions read.
    internal ObjectRef? ProspectiveEntry { get; init; }

    internal ReadOnlySpan<int> ExistingBattlefield()
    {
        var indexes = IndexesIn(ZoneType.Battlefield);
        return ProspectiveEntry is { } entry && indexes.Length > 0 && Objects[indexes[^1]].Ref == entry
            ? indexes.AsSpan(0, indexes.Length - 1) : indexes;
    }

    internal IEnumerable<int> AttachmentsOf(ObjectRef bearer)
    {
        _attachments ??= IndexAttachments();
        return _attachments[bearer];
    }

    private ILookup<ObjectRef, int> IndexAttachments()
    {
        var links = new List<(ObjectRef Bearer, int Index)>();
        foreach (var index in ExistingBattlefield())
            if (Objects[index].AttachedTo is { } bearer) links.Add((bearer, index));
        return links.ToLookup(link => link.Bearer, link => link.Index);
    }

    // The payment removes these objects from their original zones. Their new
    // zones can depend on replacements that the planner has not committed.
    internal bool HasUnprojectedManaMoves { get; init; }

    internal bool HasUnprojectedCommanderMoves { get; init; }

    /// <summary>CR 903.3e. Mana values of designated commanders outside this
    /// capture, greatest per owner. They are outside the zone indexes.</summary>
    internal IReadOnlyDictionary<PlayerRef, int>? OmittedCommanderManaValues { get; init; }

    // CR 400.2. A public count does not require the characteristics of the
    // hidden cards that make it up.
    internal IReadOnlyDictionary<ZoneType, IReadOnlyDictionary<PlayerRef, int>>? HiddenZoneCounts { get; init; }

    /// <summary>The object <paramref name="reference"/> names, or null: an
    /// object that changed zones is a new object (CR 400.7) and is not found
    /// under its old reference.</summary>
    public BoardObject? Find(ObjectRef reference) =>
        _index.TryGetValue(reference, out var i) ? Objects[i] : null;

    public BoardPlayer? Find(PlayerRef player)
    {
        foreach (var p in Players)
            if (p.Ref == player) return p;
        return null;
    }

    internal int IndexOf(ObjectRef reference) => _index.TryGetValue(reference, out var i) ? i : -1;

    /// <summary>The places in <see cref="Objects"/> of the objects in <paramref name="zone"/>,
    /// in board order. Worked out once, on first use.</summary>
    internal int[] IndexesIn(ZoneType zone)
    {
        var byZone = _byZone;
        if (byZone is null)
        {
            var lists = new Dictionary<ZoneType, List<int>>();
            for (var i = 0; i < Objects.Length; i++)
            {
                if (!lists.TryGetValue(Objects[i].Zone, out var list)) lists.Add(Objects[i].Zone, list = new List<int>());
                list.Add(i);
            }
            var last = lists.Count == 0 ? -1 : lists.Keys.Max(z => (int)z);
            byZone = new int[last + 1][];
            foreach (var (key, list) in lists) byZone[(int)key] = list.ToArray();
            // Two threads may both work it out; they get the same answer.
            _byZone = byZone;
        }
        var at = (int)zone;
        return at >= 0 && at < byZone.Length && byZone[at] is { } found ? found : [];
    }
}

/// <summary>A player, as far as characteristics depend on one.</summary>
public record BoardPlayer(PlayerRef Ref, int Life = 20, int SpellsCastThisTurn = 0, ValueObjects.ManaCounts Unspent = default,
    bool MaxSpeed = false, bool Poisoned = false, bool Monarch = false, bool CitysBlessing = false,
    int NonlandEntriesThisTurn = 0)
{
    internal bool IsInGame { get; init; } = true;
    internal bool CompletedDungeon { get; init; }
    internal bool HoldsInitiative { get; init; }
    internal virtual int HandSize => 0;
    internal virtual int PoisonCounters => Poisoned ? 1 : 0;
    internal virtual int CardsDrawnThisTurn => 0;
    internal virtual int InstantOrSorcerySpellsCastThisTurn => 0;
    internal virtual int NoncreatureSpellsCastThisTurn => 0;
    internal virtual int HistoricSpellsCastThisTurn => 0;
}

/// <summary>Additional public numbers only captured for a board that reads them.</summary>
internal sealed record BoardPlayerFacts : BoardPlayer
{
    public BoardPlayerFacts(BoardPlayer player, int hand, int poison, int draws, int instantsOrSorceries, int noncreatures, int historic = 0)
        : base(player) => (HandSize, PoisonCounters, CardsDrawnThisTurn, InstantOrSorcerySpellsCastThisTurn,
            NoncreatureSpellsCastThisTurn, HistoricSpellsCastThisTurn) = (hand, poison, draws, instantsOrSorceries, noncreatures, historic);

    internal override int HandSize { get; }
    internal override int PoisonCounters { get; }
    internal override int CardsDrawnThisTurn { get; }
    internal override int InstantOrSorcerySpellsCastThisTurn { get; }
    internal override int NoncreatureSpellsCastThisTurn { get; }
    internal override int HistoricSpellsCastThisTurn { get; }
}

/// <summary>
/// One object before any continuous effect.
/// </summary>
/// <param name="Ref">The object (CR 400.7).</param>
/// <param name="Owner">CR 108.3.</param>
/// <param name="Zone">Where it is.</param>
/// <param name="Printed">Its copiable values before any effect (CR 707.2):
/// what is printed on the card, or what the token or copy was created with,
/// as its face-up or face-down status has it (CR 708.2, 712.6). Its
/// <see cref="ObjectCharacteristics.Controller"/> is the player the object is
/// controlled by before layer 2: who it entered under or who cast it; the
/// owner off the battlefield and the stack (CR 108.4a).</param>
/// <param name="Timestamp">CR 613.7d — when it entered its zone.</param>
public sealed record BoardObject(
    ObjectRef Ref,
    PlayerRef Owner,
    ZoneType Zone,
    ObjectCharacteristics Printed,
    Timestamp Timestamp)
{
    // A board view contains only visible battlefield objects (CR 702.26b–d).
    internal bool IsPresentOnBattlefield => Zone == ZoneType.Battlefield;

    /// <summary>The counters on it (CR 122).</summary>
    public ImmutableArray<CounterOnObject> Counters { get; init; } = ImmutableArray<CounterOnObject>.Empty;

    /// <summary>The object this Aura, Equipment or Fortification is attached to (CR 301.5, 303.4).</summary>
    public ObjectRef? AttachedTo { get; init; }

    public CardSubtype? ChosenCreatureType { get; init; }

    private readonly byte _pricePaid;

    /// <summary>CR 400.7: the keyword whose alternative cost was paid for this object. One byte: there is one of these rows
    /// for every object of every board a game reads.</summary>
    internal Costs.AlternativePriceKeyword? PricePaid
    {
        get => _pricePaid == 0 ? null : (Costs.AlternativePriceKeyword)(_pricePaid - 1);
        init => _pricePaid = value is { } keyword ? checked((byte)((int)keyword + 1)) : (byte)0;
    }

    /// <summary>CR 607.2d, 607.5a: the color the permanent chose as it entered, for the abilities that came with the choice.</summary>
    public ValueObjects.ManaColor? ChosenColor { get; init; }

    /// <summary>CR 607.2a — the cards exiled with this permanent that are still in exile, in the order exiled. Each of
    /// them has a row of the board.</summary>
    internal ImmutableArray<ObjectRef> ExiledWithIt { get; init; } = ImmutableArray<ObjectRef>.Empty;

    [Flags]
    private enum Status : byte
    {
        Tapped = 1,
        Monstrous = 2,
        EnteredThisTurn = 4,
        Transformed = 8,
        Suspected = 16,
    }

    private readonly Status _status;

    public bool Tapped
    {
        get => (_status & Status.Tapped) != 0;
        init => _status = value ? _status | Status.Tapped : _status & ~Status.Tapped;
    }

    public bool Monstrous
    {
        get => (_status & Status.Monstrous) != 0;
        init => _status = value ? _status | Status.Monstrous : _status & ~Status.Monstrous;
    }

    internal bool Suspected
    {
        get => (_status & Status.Suspected) != 0;
        init => _status = value ? _status | Status.Suspected : _status & ~Status.Suspected;
    }

    /// <summary>CR 400.7: this object entered the battlefield this turn, or is entering it now (CR 614.12).</summary>
    internal bool EnteredThisTurn
    {
        get => (_status & Status.EnteredThisTurn) != 0;
        init => _status = value ? _status | Status.EnteredThisTurn : _status & ~Status.EnteredThisTurn;
    }

    /// <summary>CR 701.27h: a double-faced permanent with its back face up.</summary>
    internal bool Transformed
    {
        get => (_status & Status.Transformed) != 0;
        init => _status = value ? _status | Status.Transformed : _status & ~Status.Transformed;
    }

    /// <summary>CR 111.1 — it is a token.</summary>
    public bool IsToken { get; init; }

    /// <summary>CR 508.1k — it is an attacking creature.</summary>
    public bool Attacking { get; init; }
    public bool Blocking { get; init; }
    /// <summary>CR 506.5 — this is the only attacking creature.</summary>
    public bool AttackingAlone { get; init; }
    /// <summary>CR 509.1g, 509.4 — the current attackers this creature is blocking.</summary>
    public ImmutableArray<ObjectRef> BlockedAttackers { get; init; } = [];
    /// <summary>CR 903.3 — the card this object represents was designated as a commander.</summary>
    public bool Commander { get; init; }

    /// <summary>The announced value of a commander spell, or zero for a commander exiled face down (CR 202.3e, 406.3a).</summary>
    internal int? CommanderManaValueOverride { get; init; }

    /// <summary>CR 509.1h — it is a blocked creature.</summary>
    public bool Blocked { get; init; }

    /// <summary>CR 406.3a, 613.2b — face down in exile or on the battlefield.</summary>
    public bool FaceDown { get; init; }

    /// <summary>How many counters of <paramref name="kind"/> it has.</summary>
    public int CountOf(CounterType kind)
    {
        foreach (var counter in Counters)
            if (counter.Kind == kind) return counter.Count;
        return 0;
    }
}

/// <summary>
/// Counters of one kind on an object, with the stamp they were put with
/// (CR 613.7c: each counter gets a timestamp as it is put on).
/// </summary>
public sealed record CounterOnObject(CounterType Kind, int Count, Timestamp Since = default);
