using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 701.31 (Manifest) / CR 701.59 (Manifest dread) / CR 708.2 —
/// face-down 2/2 creature permanent that wraps an underlying card.
///
/// <para>
/// When a card is manifested, it goes onto the battlefield face-down. A
/// face-down permanent is a 2/2 colourless creature with no name, mana
/// cost, card types other than creature, or abilities (CR 708.2). The
/// underlying card's printed identity is hidden from the engine while
/// the wrapper is on the battlefield. Turn face up (CR 708.6) is
/// modelled as a battlefield <em>swap</em> from this wrapper to the
/// <see cref="UnderlyingCard"/> — preserves the simple "card identity
/// is immutable" invariant on <see cref="Card"/> while still surfacing
/// the underlying creature's printed name / mana cost / abilities once
/// the player has paid to turn it face-up.
/// </para>
///
/// <para>
/// <b>Turn face up (CR 116.2b, 701.40b, 708.7).</b> Its controller may turn it
/// face up any time they have priority, as a special action that does not use the
/// stack (<see cref="Majik.Core.Game.TurnFaceUp"/>), for the mana cost of the
/// card, when that is a creature card (<see cref="TurnUpManaCost"/>). A card
/// that is no creature card has no such action: the permanent stays a face-down
/// 2/2 creature until an effect turns it face up. The action is no ability of
/// the permanent, so an effect that removes its abilities does not take it
/// (CR 708.2a).
/// </para>
/// </summary>
public sealed class ManifestedCreature : Creature
{
    /// <summary>
    /// The card that was manifested. While the wrapper is face-down on
    /// the battlefield, the engine treats this wrapper as the visible
    /// permanent and ignores <see cref="UnderlyingCard"/>;
    /// <see cref="TryTurnFaceUp"/> swaps this wrapper out for the
    /// underlying card via <see cref="ZoneService"/> on resolution.
    /// </summary>
    public ICard UnderlyingCard { get; private set; }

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

    /// <summary>
    /// CR 701.40b, 701.58, 701.59, 708.7 — the mana cost its controller may pay to turn it face up as
    /// a special action: the mana cost of the creature card it represents. Null when that card is no
    /// creature card, or has no mana cost, whose cost cannot be paid (CR 118.6).
    /// </summary>
    internal string? TurnUpManaCost =>
        IsFaceDown && CurrentTypes.HasType(UnderlyingCard, Types.CardType.Creature)
        && !string.IsNullOrWhiteSpace(UnderlyingCard.ManaCost)
            ? UnderlyingCard.ManaCost
            : null;

    /// <summary>
    /// CR 708.7, 708.8 — turn this manifested permanent face-up. Legal only
    /// when the underlying card is a <see cref="Creature"/>
    /// (CR 701.40b). On success, removes this wrapper from the
    /// controller's battlefield and places the underlying creature in
    /// its slot, transferring controller. Returns the underlying
    /// creature now on the battlefield on success, or null on no-op
    /// (already face-up / underlying is not a creature). It takes no payment and
    /// uses no stack: the special action (<see cref="Majik.Core.Game.TurnFaceUp"/>)
    /// pays first, and an effect that turns it face up (Hauntwoods Shrieker) pays
    /// nothing. Either way <see cref="PermanentTurnedFaceUp"/> is published.
    /// </summary>
    /// <param name="zones">
    /// Retained for existing callers. Turning face up never moves the permanent.
    /// </param>
    public Permanent? TryTurnFaceUp(ZoneService? zones = null) => TryTurnFaceUp(libraryTopSight: default);

    internal Permanent? TryTurnFaceUp(LibraryTopProposalVisibility.Scope libraryTopSight)
    {
        if (!IsFaceDown) return null;
        // CR 701.40b — only a creature card may be turned face up this way.
        if (UnderlyingCard is not Permanent creatureUnderneath
            || !CurrentTypes.HasType(creatureUnderneath, Types.CardType.Creature)) return null;

        var controller = Controller ?? Owner;
        if (controller is null) return null;

        // The id the object was known by while face down (CR 708.2), before the flag goes.
        var faceDownId = FaceDownId ?? InstanceId;

        // Mark flag off first so any zone-event listeners that consult
        // IsFaceDown see the face-up state during the swap.
        ClearFaceDownState();

        // CR 708.8 — not a zone change: the creature takes this face-down
        // object's place and status; nothing leaves or enters (#3929). With
        // or without a zone service: no move is made either way.
        creatureUnderneath.SetOwner(Owner ?? controller);
        creatureUnderneath.SetController(controller);
        Services.ZoneService.TurnFaceUpInPlace(this, creatureUnderneath, controller);

        libraryTopSight.Dispose(); // CR 401.5 — the paid special action has finished.
        // CR 708.8 — it is the same permanent, turned face up: an ability that triggers on that
        // reads this, whichever way it was turned.
        creatureUnderneath.AnnounceTurnFaceUp(faceDownId);
        return creatureUnderneath;
    }
}
