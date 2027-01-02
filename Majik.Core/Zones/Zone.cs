using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>
/// Generic zone implementation.
/// Manages a collection of cards.
/// <para>
/// CR 403.1 — there is one battlefield. A player's battlefield list is the part
/// of it that player <b>controls</b> (CR 110.2), whoever owns the cards: a
/// change of control hands the permanent over (<see cref="HandOver"/>), and
/// removing a permanent through any player's list takes it off the
/// battlefield. Read "you control" from your own list; read "you own" from
/// every player's list by <see cref="ICard.Owner"/>.
/// </para>
/// <para>
/// #3882 / #3929 / #3933 — a player's graveyard, exile, battlefield and
/// library are the one funnel every move into them goes through. A move made through
/// <see cref="ZoneService"/> is already replaced and announced. Every other
/// way a card is put into one of them (a cost, a keyword, a binder or a card
/// definition that takes the card out of its zone and adds it here) is a move
/// the game has not seen: in a live game (a zone service is registered for
/// the zone's player) <see cref="AddCard"/> hands it to
/// <see cref="ZoneService.CommitDirectMove"/>, which consults the replacement
/// effects (CR 614), commits the move once (one zone change, CR 400.7) and
/// announces it once with its last-known controller (CR 603.6a, 603.10a).
/// A card already in a zone of this type (a control change, a reorder such as
/// a scry or "the rest on the bottom") is not moving and is added as it is. A
/// direct add keeps its position: <see cref="InsertCardAt"/> at the index
/// asked for (a library's top is index 0, CR 401.7), <see cref="AddCard"/> at
/// the end (a library's bottom).
/// </para>
/// <para>
/// The card's zone is where the list that holds it is: in a live game a
/// caller's own "its zone is now X" (<see cref="CardInternalExtensions.SetZone"/>)
/// for a funnelled zone neither moves the card nor counts as a zone change
/// (<see cref="Card.Zone"/>). Set before the add, the add makes the move; set
/// after a replacement sent the card elsewhere, it is ignored.
/// </para>
/// </summary>
public class Zone : IZone
{
    private readonly List<ICard> _cards = new();
    private readonly Player? _player;
    // A library can project a cast probe. A battlefield can hide phased
    // permanents. The common path has neither and returns the existing list.
    private object? _readOverride;

    // These objects can supply CR 702.145 or 702.179 keywords. The rules
    // still read effective characteristics, including the current face and losses.
    private Dictionary<Card, RuleKeyword>? _ruleKeywordCandidates;

    internal bool MaySupplyRuleKeyword(RuleKeyword keywords)
    {
        if (_ruleKeywordCandidates is null) return false;
        foreach (var (card, possible) in _ruleKeywordCandidates)
            if ((possible & keywords) != 0 && card is Permanent { IsPhasedOut: false }) return true;
        return false;
    }

    internal void RefreshRuleKeywordCandidate(Card card)
    {
        if (Type != ZoneType.Battlefield || card is not Permanent) return;
        var possible = card.IntrinsicRuleKeywords();
        if (possible == RuleKeyword.None) ForgetRuleKeywordCandidate(card);
        else (_ruleKeywordCandidates ??= new(ReferenceEqualityComparer.Instance))[card] = possible;
    }

    internal void ForgetRuleKeywordCandidate(Card card) => _ruleKeywordCandidates?.Remove(card);

    public ZoneType Type { get; }
    public string Name { get; }
    public int Count => _readOverride switch
    {
        null => _cards.Count,
        PhasedBattlefield phased => View(phased).Count,
        _ => ProjectedCards?.Count ?? _cards.Count,
    };

    private ThreadLocal<IReadOnlyList<ICard>?>? LibraryProjection =>
        _readOverride as ThreadLocal<IReadOnlyList<ICard>?>;

    private IReadOnlyList<ICard>? ProjectedCards => LibraryProjection?.Value;
    internal bool HasProjectedCards => ProjectedCards is not null;

    internal LibraryReadProjection ReadWithout(ICard proposed)
    {
        RequireLibrary();
        var view = (ThreadLocal<IReadOnlyList<ICard>?>)LazyInitializer.EnsureInitialized(
            ref _readOverride, static () => new ThreadLocal<IReadOnlyList<ICard>?>());
        return new(view, CardsView.Where(card => !ReferenceEquals(card, proposed)).ToArray(),
            _player?.Game?.Services.Effects);
    }

    internal LibraryReadProjection? ReadActual() =>
        LibraryProjection is { Value: not null } view ? new(view, cards: null, _player?.Game?.Services.Effects) : null;

    internal IReadOnlyList<ICard> ActualCardsView
    {
        get
        {
            RequireLibrary();
            return _cards;
        }
    }

    private void RequireLibrary()
    {
        if (Type != ZoneType.Library)
            throw new InvalidOperationException("A library projection requires a library.");
    }

    internal IReadOnlyList<ICard> RetainedCardsView => ProjectedCards ?? _cards;

    IReadOnlyList<ICard> IZone.RetainedCardsView => RetainedCardsView;

    // False is conclusive. A stale present view may still be invalidated after
    // the last phased object returns or leaves.
    internal bool MayHoldPhasedOutCards => _readOverride is PhasedBattlefield;

    // CR 702.26b-d. Status changes keep the card in this list, at its old index.
    // Forget the view in constant time; the first read makes it again in retained
    // order, with no extra work for later indices or enumerations.
    internal void PhasedStatusChanged(bool phasedOut)
    {
        if (_readOverride is PhasedBattlefield phased) phased.Present = null;
        else if (phasedOut) _readOverride = new PhasedBattlefield();
    }

    private void MembershipChanged(ICard card)
    {
        if (Type == ZoneType.Battlefield) PhasedStatusChanged(card is Permanent { IsPhasedOut: true });
        if (Type == ZoneType.Hand) _player?.Game?.Services.Effects.PlayerFactsChanged(Effects.GrantMutation.Hand);
    }

    // The permanents are asked, not counted as they come and go: a move ends the
    // object, and its status with it, before the list lets the card go (CR 400.7).
    private IReadOnlyList<ICard> View(PhasedBattlefield phased)
    {
        if (phased.Present is { } existing) return existing;
        var hidden = 0;
        foreach (var card in _cards)
            if (card is Permanent { IsPhasedOut: true }) hidden++;
        if (hidden == 0)
        {
            _readOverride = null;
            return _cards;
        }

        var present = new ICard[_cards.Count - hidden];
        var index = 0;
        foreach (var card in _cards)
            if (card is not Permanent { IsPhasedOut: true }) present[index++] = card;
        return phased.Present = present;
    }

    // There from the first permanent that phases out to the first read that finds none.
    private sealed class PhasedBattlefield
    {
        public ICard[]? Present { get; set; }
    }

    // CR 401.4, 701.20d. The order was judged against the current prefix. Update that prefix in place
    // and end any reveals before changing which card is on top.
    internal void ReorderLibraryTop(IReadOnlyList<ICard> order)
    {
        for (var i = 0; i < order.Count; i++) ReorderLibraryCard(_cards[i]);
        for (var i = 0; i < order.Count; i++) _cards[i] = order[i];
    }

    // CR 701.24b. Exclude the found card from the shuffle and finish the order
    // before any observer can see the top. No card leaves the library.
    internal void ShufflePuttingOnTop(GameRandom random, ICard found)
    {
        var index = _cards.IndexOf(found);
        if (index < 0)
        {
            Shuffle(random);
            return;
        }

        for (var i = 0; i < _cards.Count; i++)
            if (i != index || index != 0) ReorderLibraryCard(_cards[i]);
        if (index > 0)
        {
            _cards.RemoveAt(index);
            _cards.Insert(0, found);
        }
        random.Shuffle(_cards, start: 1);
    }

    // CR 701.24b: keep selected cards in order and shuffle only the rest.
    internal void ShufflePuttingOnTop(GameRandom random, IReadOnlyList<ICard> found)
    {
        var selected = new HashSet<ICard>(found, ReferenceEqualityComparer.Instance);
        var present = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var card in _cards)
        {
            ReorderLibraryCard(card);
            if (selected.Contains(card)) present.Add(card);
        }
        _cards.RemoveAll(present.Contains);
        var ordered = found.Where(present.Remove).ToArray();
        _cards.InsertRange(0, ordered);
        random.Shuffle(_cards, start: ordered.Length);
    }

    // The selected objects are already here and remain here (CR 401.4, 701.20d).
    // Compact once, preserving every unselected slot's relative order.
    internal void ReorderToBottom(List<ICard> order)
    {
        var selected = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var card in order)
            if (selected.Add(card)) ReorderLibraryCard(card);
        _cards.RemoveAll(selected.Contains);
        foreach (var card in order)
            if (selected.Remove(card)) _cards.Add(card);
    }

    // CR 401.4. Finish one simultaneous placement before notifying observers.
    // Only the arriving cards exchange slots. No card changes zones again.
    internal void OrderArrivals(IReadOnlyList<ICard> order)
    {
        var missing = new HashSet<ICard>(order, ReferenceEqualityComparer.Instance);
        var slots = new List<int>(order.Count);
        for (var i = 0; i < _cards.Count; i++)
            if (missing.Remove(_cards[i])) slots.Add(i);
        var slot = 0;
        foreach (var card in order)
            if (!missing.Contains(card)) _cards[slots[slot++]] = card;
        if (_readOverride is PhasedBattlefield phased) phased.Present = null;
    }

    public Zone(ZoneType type, string name)
        : this(type, name, player: null)
    {
    }

    /// <summary>A zone of <paramref name="player"/>'s (their
    /// <see cref="ZoneManager"/>); the funnelled ones route direct adds
    /// through the live zone service.</summary>
    internal Zone(ZoneType type, string name, Player? player)
    {
        Type = type;
        Name = name;
        _player = player;
    }

    /// <summary>The player whose zone this is; null for a free-standing zone.
    /// A battlefield's player controls what enters it (CR 110.2).</summary>
    internal Player? Player => _player;

    /// <summary>#3929 / #3933 — the destinations whose direct adds are
    /// funnelled. A card already in a library that is put back into it (scry,
    /// surveil, "put the rest on the bottom", a shuffle) is not moving: it
    /// needs no zone-change event. Reordering a revealed card still ends
    /// its identity (CR 701.20d). Hand (#3932) follows.</summary>
    internal static bool IsFunnelled(ZoneType type) =>
        type is ZoneType.Graveyard or ZoneType.Exile or ZoneType.Battlefield or ZoneType.Library;

    /// <summary><see cref="IsFunnelled(ZoneType)"/> for this card. A back-face
    /// object exists only on the stack and the battlefield (CR 712.6a), so a
    /// direct add of one to a hand too is the zone service's move, which puts
    /// the double-faced card there instead.
    /// <para>CR 903.9b — so is a direct add of a commander to a hand, until
    /// every hand is funnelled (#3932): its owner may put it into the command
    /// zone instead, which only a move the zone service makes can offer. A
    /// draw, a bounce and a return from a graveyard are all asked this way.</para>
    /// </summary>
    internal static bool IsFunnelled(ZoneType type, Card card) =>
        IsFunnelled(type)
        || (type == ZoneType.Hand
            && (card.BackFaceOf is not null || card.Owner?.Game?.Commanders.IsCommander(card) == true));

    public void AddCard(ICard card)
    {
        if (card == null)
        {
            throw new ArgumentNullException(nameof(card));
        }

        if (card is Card { HasLeftTheGame: true }) return; // CR 800.4d
        if (HandleReservedAdd(card, index: null)) return;
        if (OwnersZoneFor(card) is { } owners) { owners.AddCard(card); return; }
        if (!TryFunnel(card, index: null)) PlaceDirect(card, index: null);
    }

    public bool RemoveCard(ICard card)
    {
        if (ZoneService.BlocksUnownedZoneWrite(card)) return false;
        var index = _cards.IndexOf(card);
        var removed = index >= 0;
        if (removed)
        {
            _cards.RemoveAt(index);
            MembershipChanged(card);
            if (card is Card held && ReferenceEquals(held.HeldBy, this))
            {
                held.HeldBy = null;
                held.RemovedFrom = (this, index);
            }
        }
        // CR 403.1 — one battlefield: another player controls the permanent.
        if (!removed && Type == ZoneType.Battlefield && _player is not null
            && card is Card { HeldBy: Zone { Type: ZoneType.Battlefield } elsewhere } && !ReferenceEquals(elsewhere, this))
        {
            return elsewhere.RemoveCard(card);
        }
        return removed;
    }

    /// <summary>CR 400.3 — a permanent that would go to a library, hand,
    /// graveyard or exile list other than its owner's goes to its owner's: its
    /// controller's lists are not where it belongs. Null when this is the
    /// list to use.</summary>
    private IZone? OwnersZoneFor(ICard card) =>
        _player is not null
        && Type is ZoneType.Library or ZoneType.Hand or ZoneType.Graveyard or ZoneType.Exile
        && card is Card { Zone: ZoneType.Battlefield, Owner: { } owner }
        && !ReferenceEquals(owner, _player)
            ? owner.Zones.GetZone(Type)
            : null;

    /// <summary>CR 110.2 — move <paramref name="card"/> from this battlefield
    /// list to <paramref name="to"/>, its new controller's. Not a zone change:
    /// it is the same object (CR 400.7), so nothing else about it moves.</summary>
    internal void HandOver(Card card, Zone to)
    {
        if (ReferenceEquals(this, to) || !_cards.Remove(card)) return;
        to._cards.Add(card);
        MembershipChanged(card);
        to.MembershipChanged(card);
        card.HeldBy = to;
    }

    // All membership writes precede registration rebinding. Keep survivors and new arrivals in order (CR 110.2).
    internal static void HandOverTogether(IReadOnlyList<(Permanent Card, Zone From, Zone To)> transfers)
    {
        if (transfers.Count == 0) return;
        var leaving = new Dictionary<Zone, HashSet<ICard>>();
        foreach (var (card, from, _) in transfers)
        {
            if (!leaving.TryGetValue(from, out var cards)) leaving.Add(from, cards = new(ReferenceEqualityComparer.Instance));
            cards.Add(card);
        }
        foreach (var (zone, cards) in leaving) zone._cards.RemoveAll(cards.Contains);
        foreach (var (card, from, to) in transfers)
        {
            to._cards.Add(card);
            from.MembershipChanged(card);
            to.MembershipChanged(card);
            card.HeldBy = to;
        }
    }

    /// <summary>CR 734.1 — this list holds <paramref name="cards"/> again, in their order. Not a
    /// move: the caller restores the objects themselves.</summary>
    internal void HoldAgain(IReadOnlyList<ICard> cards)
    {
        foreach (var card in _cards)
            if (card is Card held && ReferenceEquals(held.HeldBy, this)) held.HeldBy = null;
        _cards.Clear();
        _cards.AddRange(cards);
        foreach (var card in cards)
        {
            if (card is not Card held) continue;
            held.HeldBy = this;
            held.RemovedFrom = null;
        }
    }

    // CR 734.1. Called after the saved objects and their holders are both restored.
    internal void RestorePhasedMembership()
    {
        if (Type != ZoneType.Battlefield) return;
        _readOverride = null;
        foreach (var card in _cards)
            MembershipChanged(card);
    }

    public bool ContainsCard(ICard card)
    {
        if (_readOverride is null) return _cards.Contains(card);
        if (_readOverride is PhasedBattlefield && card is Permanent { IsPhasedOut: true }) return false;
        return ProjectedCards is { } projected ? projected.Contains(card) : _cards.Contains(card);
    }

    public IEnumerable<ICard> GetCards()
    {
        return CardsView.ToList();
    }

    /// <inheritdoc cref="IZone.CardsView"/>
    public IReadOnlyList<ICard> CardsView => _readOverride switch
    {
        null => _cards,
        PhasedBattlefield phased => View(phased),
        _ => ProjectedCards ?? _cards,
    };

    public void Clear()
    {
        foreach (var card in _cards)
        {
            if (card is Card held && ReferenceEquals(held.HeldBy, this)) held.HeldBy = null;
        }
        _cards.Clear();
        if (_readOverride is PhasedBattlefield) _readOverride = null;
    }

    public void InsertCardAt(int index, ICard card)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        if (card is Card { HasLeftTheGame: true }) return; // CR 800.4d
        if (HandleReservedAdd(card, index)) return;
        if (OwnersZoneFor(card) is { } owners) { owners.InsertCardAt(index, card); return; }
        if (!TryFunnel(card, index)) PlaceDirect(card, index);
    }

    private void PlaceDirect(ICard card, int? index)
    {
        // Only a same-library reinsertion reorders this card. A draw, cast or other
        // removal leaves the rest alone. CR 734.1 restorations use Place directly.
        if (Type == ZoneType.Library && card is Card { RemovedFrom: { } removed }
            && ReferenceEquals(removed.Zone, this))
            ReorderLibraryCard(card);
        Place(card, index);
    }

    private static void ReorderLibraryCard(ICard card)
    {
        // Check the old top before the order changes. A standing permission can
        // independently show the new top after the reorder (CR 401.5, 701.20d–e).
        if (card is Card { Zone: ZoneType.Library } current
            && (HiddenZoneReveals.HasLiveGrant(current)
                || SeatCardView.StandingLibrarySight(current, current.Owner) != Rules.LibraryTopVisibility.Hidden))
            current.ReorderRevealedLibraryCard();
    }

    private bool HandleReservedAdd(ICard card, int? index)
    {
        if (!ZoneService.BlocksUnownedZoneWrite(card)) return false;
        // CR 614.6. A battlefield move may go through the funnel to compete
        // in the awaited event that already holds this source.
        if (Type == ZoneType.Battlefield) TryFunnel(card, index, requiresOwnedReservation: true);
        return true;
    }

    /// <summary>Put <paramref name="card"/> into this list (at
    /// <paramref name="index"/>, clamped, or on the end) and set its zone: the
    /// list operation itself. A zone-service commit places the card it moves
    /// here; everything else goes through <see cref="AddCard"/>.</summary>
    internal void Place(ICard card, int? index)
    {
        if (_cards.Contains(card)) return;
        // CR 613.1f, 702.131d. Starting permanents must join the layers
        // before Ascend checks their abilities or publishes the blessing.
        using var placement = Type == ZoneType.Battlefield ? Primitives.Fx.ChangeTogether(_player) : null;
        if (index is { } at) _cards.Insert(Math.Clamp(at, 0, _cards.Count), card);
        else _cards.Add(card);
        MembershipChanged(card);
        if (card is Card held)
        {
            held.HeldBy = this;
            held.RemovedFrom = null;
        }
        card.SetZone(Type);
        if (Type == ZoneType.Battlefield) JoinTheGamesLayers(card);
    }

    /// <summary>
    /// #3973 / #4037 — CR 111.4, 613.1: a permanent on the battlefield is
    /// affected by continuous effects like any other, token or card. In a live
    /// game every permanent that arrives here reads its characteristics through the game's
    /// layer system, so an effect registered on it ("until end of turn" pumps,
    /// -X/-X, "can't block", anthems) applies. A token made by any path, a
    /// copy, or a card a factory wired to another service all get the game's
    /// one service; nothing else needs to wire it.
    /// </summary>
    private void JoinTheGamesLayers(ICard card)
    {
        if (card is not Permanent permanent || _player is null) return;
        var layers = _player.Game?.Services.Effects
            ?? (ZoneServiceRegistry.Get(_player) is null
                ? null : Majik.Core.Effects.ContinuousEffectsServiceProvider.Get(_player));
        if (layers is not null && !ReferenceEquals(permanent.ActiveEffects, layers))
        {
            permanent.ActiveEffects = layers;
        }
    }

    /// <summary>Hand a direct add to the live zone service; false when it is
    /// not a move (the card is already in a zone of this type, or the zone
    /// service is committing it), the zone is not funnelled, or no game is
    /// live.</summary>
    private bool TryFunnel(ICard card, int? index, bool requiresOwnedReservation = false)
    {
        if (_player is null || card is not Card moving || !IsFunnelled(Type, moving)) return false;
        if (moving.IsCommitting) return false;
        if (moving.Zone == Type || _cards.Contains(card)) return false;
        var zones = ZoneServiceRegistry.Get(_player);
        if (zones is null || requiresOwnedReservation && !zones.CanEnlistMove(moving, requiresOwnedReservation: true)) return false;
        zones.CommitDirectMove(moving, moving.Zone, this, index);
        return true;
    }

    /// <summary>
    /// CR 701.24 — Fisher-Yates shuffle of the underlying card list in
    /// place. <paramref name="random"/> is required so deterministic
    /// replay is preserved (seeded RNG → identical sequence).
    ///
    /// We only shuffle when ordering is meaningful — Library is the
    /// canonical caller; Battlefield / Hand / Graveyard are spec'd to
    /// no-op on shuffle but the operation is still safe (it just
    /// re-orders an order-insensitive collection).
    /// </summary>
    public void Shuffle(GameRandom random)
    {
        if (random == null) throw new ArgumentNullException(nameof(random));
        // CR 701.20d. Even a card that happens to end up in its old slot took
        // part in the shuffle. A proposed library spell is already off this list.
        if (Type == ZoneType.Library)
            foreach (var card in _cards) ReorderLibraryCard(card);
        if (_cards.Count < 2) return;
        random.Shuffle(_cards);
        if (_readOverride is PhasedBattlefield phased) phased.Present = null;
    }
}
