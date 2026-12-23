using Majik.Core.Players;

namespace Majik.Core.Cards;

/// <summary>
/// CR 701.40a, 701.58a, 708.2 — a face-down 2/2 creature permanent that stands for a card which is no creature
/// card. Such a card can't be turned face up (CR 701.40b, 701.40g).
///
/// <para>
/// A manifested or cloaked <em>creature</em> card is not wrapped: the card itself is the face-down permanent
/// (<see cref="Permanent.IsFaceDown"/>), so turning it face up leaves it the same object (CR 708.8). This class is
/// also what an entry is judged as before it happens (CR 614.12), whichever the card is.
/// </para>
/// </summary>
public sealed class ManifestedCreature : Creature
{
    /// <summary>The card that was manifested.</summary>
    public ICard UnderlyingCard { get; private set; }

    /// <summary>CR 701.58a — cloaked: the face-down permanent has ward {2}.</summary>
    internal bool IsCloaked { get; init; }

    // CR 708.2, 708.8 — this permanent is that card, face down: one object,
    // one ObjectRef, whichever of the two C# objects holds it.
    private protected override Card Identity => UnderlyingCard as Card ?? this;

    // This object was made for this face-down permanent: its own id has been
    // shown for no card, so it is the id everyone may know it by.
    private protected override Guid NewFaceDownId() => InstanceId;

    /// <summary>
    /// Construct a face-down 2/2 manifested creature wrapping
    /// <paramref name="underlying"/>. The wrapper starts face-down.
    /// Owner/controller/zone wiring is the caller's responsibility
    /// (typically <see cref="Majik.Core.Effects.ManifestDreadEffect"/>).
    /// </summary>
    /// <summary>
    /// Sentinel name surfaced by face-down manifested permanents. CR
    /// 708.2 — the permanent has no name; this is an internal label
    /// so the engine's name-required <see cref="Card"/> ctor accepts
    /// the wrapper. Tribal / name-matters effects MUST NOT match
    /// against this sentinel — the convention is to skip face-down
    /// permanents from name-matters lookups.
    /// </summary>
    public const string FaceDownName = "(face-down manifested creature)";

    public ManifestedCreature(ICard underlying)
        : base(
            name: FaceDownName,
            manaCost: string.Empty,
            power: 2,
            toughness: 2)
    {
        UnderlyingCard = underlying ?? throw new ArgumentNullException(nameof(underlying));
        IsToken = false;
        MarkFaceDown();
    }

    /// <summary>Simulation copy constructor. Chains through
    /// <see cref="Creature(Creature)"/> for base + Creature + Permanent runtime
    /// state. The card it represents is a card of the game like any other
    /// (CR 708.2): the copy represents the COPY's card, set by
    /// <see cref="RelinkReferences"/> once every card is copied. The face-down
    /// status is already carried by <see cref="Permanent.IsFaceDown"/> via the
    /// base copy.
    /// </summary>
    private ManifestedCreature(ManifestedCreature src) : base(src)
    {
        // Until relinked. Never left so: GameStateCloner copies the
        // represented card with the permanent (ZoneService.StandsFor).
        UnderlyingCard = src.UnderlyingCard;
        IsCloaked = src.IsCloaked;
    }

    /// <summary>
    /// #4757 / CR 708.2, 708.8 — a simulated copy's face-down permanent
    /// represents the copy's card: turning it face up, or its leaving the
    /// battlefield, acts on that card and never on the live game's.
    /// </summary>
    internal override void RelinkReferences(
        Card src,
        IReadOnlyDictionary<Guid, ICard> cards,
        IReadOnlyDictionary<Player, Player> players)
    {
        base.RelinkReferences(src, cards, players);
        var represented = ((ManifestedCreature)src).UnderlyingCard;
        if (cards.TryGetValue(represented.InstanceId, out var copied)) UnderlyingCard = copied;
    }

    /// <inheritdoc cref="Card.CloneForSim"/>
    internal override Card CloneForSim() => new ManifestedCreature(this);
}
