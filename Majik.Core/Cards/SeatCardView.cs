using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// One card as one seat may observe it (CR 400.2, 401.2-3, 402.3, 406.3,
/// 708.2-6): the judge the API's snapshots and the bot share. Three things are
/// kept apart. <see cref="Key"/> is how the seat names the object. The members
/// here are its current characteristics, what the object is now. And
/// <see cref="TryGetFace"/> is the physical card, which the seat learns only
/// where it may look. A value over the live card: nothing is copied or
/// allocated by asking, and nothing here leads back to the card.
/// </summary>
public readonly struct SeatCardView
{
    private readonly Player _viewer;
    private readonly ICard _card;
    private readonly ISpell? _spell;

    private SeatCardView(Player viewer, ICard card, ISpell? spell) =>
        (_viewer, _card, _spell) = (viewer, card, spell);

    /// <summary><paramref name="card"/> as <paramref name="viewer"/> sees it
    /// where it is now.</summary>
    public static SeatCardView Of(Player viewer, ICard card)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(card);
        return new(viewer, card, null);
    }

    /// <summary>A spell on the stack as <paramref name="viewer"/> sees it: its
    /// controller, not the card's owner, may look at one cast face down
    /// (CR 708.5).</summary>
    public static SeatCardView Of(Player viewer, ISpell spell)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(spell);
        return new(viewer, spell.Card, spell);
    }

    /// <summary>The id this seat knows the object by (CR 708.2, 406.3).</summary>
    public Guid Key => IsFaceDown ? KeyFor(_card, _viewer, _spell)
        : MayKnowFace ? _card.InstanceId : Guid.Empty;

    /// <summary>CR 108.3. Public in every zone.</summary>
    public Guid? OwnerId => _card.Owner?.Id;

    /// <summary>CR 109.4. A spell's controller, else the card's.</summary>
    public Guid? ControllerId => (_spell?.Controller ?? _card.Controller)?.Id;

    public ZoneType Zone => _card.Zone;

    /// <summary>A face-down permanent or spell (CR 708.2), or a card exiled
    /// face down (CR 406.3).</summary>
    public bool IsFaceDown => IsFaceDownPermanent(_card) || IsExiledFaceDown(_card);

    /// <summary>Whether the seat may know which physical card this is: a card
    /// in a public zone face up, a face-down object it may look at, or a card
    /// of a hidden zone it has in hand, is shown, or looks at now.</summary>
    public bool MayKnowFace
    {
        get
        {
            if (IsFaceDownPermanent(_card)) return MayLookAtFaceDown(_card, _viewer, _spell);
            switch (_card.Zone)
            {
                case ZoneType.Graveyard:
                case ZoneType.Command:
                    return true;
                case ZoneType.Battlefield:
                case ZoneType.Stack:
                    return true;
                case ZoneType.Exile:
                    // A manifest's underlying card is parked at Exile without
                    // belonging to that zone. Only its wrapper may grant a look.
                    return _card is not Card { HeldBy: null }
                        && (!IsExiledFaceDown(_card) || MayLookAtFaceDown(_card, _viewer));
                case ZoneType.Hand:
                    return HandReveals.IsVisibleTo(_card, _viewer);
                case ZoneType.Library:
                    // CR 401.2 — nobody, the owner included: only a live look,
                    // search or reveal, or a card played with the top visible.
                    return HiddenZoneReveals.GrantsSight(_card, _viewer)
                        || StandingLibrarySight(_card, _viewer) != LibraryTopVisibility.Hidden;
                default:
                    return false;
            }
        }
    }

    /// <summary>The standing library-top visibility for this recipient, independent of a concrete decision's look or search.</summary>
    internal static LibraryTopVisibility StandingLibrarySight(ICard card, Player? viewer) => card.Owner is { } owner
        ? LibraryTopPlayPermissions.VisibilityOf(card, owner) switch
        {
            LibraryTopVisibility.Public => LibraryTopVisibility.Public,
            LibraryTopVisibility.Controller when viewer is { IsInGame: true } && ReferenceEquals(owner, viewer)
                => LibraryTopVisibility.Controller,
            _ => LibraryTopVisibility.Hidden,
        } : LibraryTopVisibility.Hidden;

    // ── Current characteristics ─────────────────────────────────────────

    // CR 406.3: a card exiled face down has none. A face-down permanent or
    // spell has its own, public (CR 708.2a). Else they are the card's, where
    // the seat may see it.
    private bool HasCharacteristics =>
        IsFaceDownPermanent(_card) || !IsExiledFaceDown(_card) && MayKnowFace;

    /// <summary>The object's current name; empty when it has none (CR 708.2a)
    /// or the seat cannot see it.</summary>
    public string Name => IsFaceDown || !HasCharacteristics ? "" : CardNames.Current(_card).Display;

    /// <summary>Whether the object has <paramref name="type"/> now.</summary>
    public bool HasType(CardType type)
    {
        if (!HasCharacteristics) return false;
        // Without the layers (a spell, a hand-made card) a face-down object is
        // a creature and nothing else: never the card's printed types.
        if (UsesFaceDownSeed)
            return type == CardType.Creature;
        return CurrentCharacteristics.HasType(_card, type);
    }

    /// <summary>The object's current mana value (CR 202.3); null when the
    /// seat cannot tell (a hidden card, a card exiled face down).</summary>
    public int? ManaValue
    {
        get
        {
            if (!HasCharacteristics) return null;
            if (IsFaceDownPermanent(_card)) return 0;
            if (_spell is { } spell) return SpellManaValue.Of(spell);
            return _card is Permanent { Zone: ZoneType.Battlefield } permanent
                ? permanent.GetEffectiveManaValue()
                : SpellManaValue.Of(_card);
        }
    }

    /// <summary>The object's current power; null when it is no creature or the
    /// seat cannot see it.</summary>
    public int? Power => UsesFaceDownSeed ? Effects.ContinuousEffectsService.FaceDownSize
        : HasType(CardType.Creature) && _card is Permanent permanent ? permanent.GetEffectivePower() : null;

    /// <summary>The object's current toughness; see <see cref="Power"/>.</summary>
    public int? Toughness => UsesFaceDownSeed ? Effects.ContinuousEffectsService.FaceDownSize
        : HasType(CardType.Creature) && _card is Permanent permanent ? permanent.GetEffectiveToughness() : null;

    private bool UsesFaceDownSeed => IsFaceDownPermanent(_card)
        && _card is not Permanent { Zone: ZoneType.Battlefield, ActiveEffects: not null };

    // ── The physical card ───────────────────────────────────────────────

    /// <summary>The physical card, when the seat may know it: the one a
    /// face-down or back-face object stands for (CR 708.9, 712.6a). False, and
    /// nothing of it, otherwise.</summary>
    public bool TryGetFace(out SeatCardFace face)
    {
        if (!MayKnowFace)
        {
            face = default;
            return false;
        }
        face = new(ZoneService.StandsFor(_card) ?? RepresentedCard(_card));
        return true;
    }

    // ── The face-down judge, shared with the API ────────────────────────

    internal static ICard RepresentedCard(ICard card) =>
        card is ManifestedCreature manifested ? manifested.UnderlyingCard : card;

    /// <summary>CR 708.2 / 708.4 / 708.9 — a face-down permanent or spell: one
    /// that left the battlefield or stack was revealed, and its card is face up
    /// in its new zone.</summary>
    internal static bool IsFaceDownPermanent(ICard? card) =>
        card is Permanent { IsFaceDown: true } permanent
        && (permanent.Zone is ZoneType.Battlefield or ZoneType.Stack || permanent.HasFaceDownCastFace);

    /// <summary>CR 406.3 — a card in exile face down.</summary>
    internal static bool IsExiledFaceDown(ICard? card) =>
        card is Card { IsExiledFaceDown: true, HasFaceDownCastFace: false };

    /// <summary>CR 708.5 / 406.3 — may <paramref name="viewer"/> look at this
    /// face-down object: the controller of a face-down permanent or spell, the
    /// players an exiling effect names for a card exiled face down.</summary>
    internal static bool MayLookAtFaceDown(ICard card, Player viewer, ISpell? spell = null) => viewer.IsInGame && card switch
    {
        Card { IsExiledFaceDown: true, HasFaceDownCastFace: false } exiled => exiled.MayLookAtFaceDownExile(viewer),
        Permanent permanent => ReferenceEquals(FaceDownController(permanent, spell), viewer),
        _ => false,
    };

    internal static Player? FaceDownController(Permanent permanent, ISpell? spell = null) =>
        spell?.Controller ?? (permanent.HasFaceDownCastFace
            ? permanent.Owner?.Game?.Services.Stack.FindCast(permanent)?.Caster : null)
        ?? permanent.Controller ?? permanent.Owner;

    /// <summary>A face-down object <paramref name="viewer"/> may not look at:
    /// they get none of its identity.</summary>
    internal static bool IsConcealedFrom(ICard? card, Player viewer) =>
        card is Card { FaceDownId: not null } && !MayLookAtFaceDown(card, viewer);

    /// <summary>The id <paramref name="viewer"/> knows <paramref name="card"/>
    /// by: its <see cref="ICard.InstanceId"/>, or for a face-down object they
    /// may not look at, <see cref="Card.FaceDownId"/>.</summary>
    internal static Guid KeyFor(ICard card, Player viewer, ISpell? spell = null) =>
        card is Card { FaceDownId: { } hidden } && !MayLookAtFaceDown(card, viewer, spell)
            ? hidden : card.InstanceId;
}

/// <summary>A physical card a seat may know (<see cref="SeatCardView.TryGetFace"/>).</summary>
public readonly struct SeatCardFace
{
    private readonly ICard _card;

    internal SeatCardFace(ICard card) => _card = card;

    public string Name => _card is Card card ? card.SplitSpec?.Name ?? card.PrintedName : _card.Name;

    public int ManaValue => _card is Card card ? card.ManaValueForPrintInspection : SpellManaValue.Of(_card);

    // On the battlefield or stack the current types are the layers' (a face-down
    // Forest is no land): the card's are the ones it prints.
    public bool HasType(CardType type) => _card is Card card
        ? card.TypesForPrintInspection.Contains(type)
        : CurrentCharacteristics.HasType(_card, type);

    public bool HasSubtype(CardSubtype subtype) => _card is Card card
        ? card.SubtypesForPrintInspection.Contains(subtype)
        : CurrentCharacteristics.HasSubtype(_card, subtype);

    /// <summary>The power and toughness the card prints (CR 208.1); null when it prints none.</summary>
    public (int Power, int Toughness)? PowerAndToughness =>
        _card is Permanent permanent ? permanent.PowerAndToughnessForPrintInspection : null;
}
