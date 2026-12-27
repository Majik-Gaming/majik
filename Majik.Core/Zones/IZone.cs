using Majik.Core.Cards;
using Majik.Core.Random;

namespace Majik.Core.Zones;

/// <summary>
/// Base interface for zones.
/// Zones are containers for cards.
/// </summary>
public interface IZone
{
    /// <summary>
    /// The type of zone.
    /// </summary>
    ZoneType Type { get; }

    /// <summary>
    /// The name of the zone.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Number of cards present under the rules (CR 702.26b).
    /// </summary>
    int Count { get; }

    /// <summary>
    /// Add a card to this zone.
    /// </summary>
    void AddCard(ICard card);

    /// <summary>
    /// Remove a card from this zone.
    /// </summary>
    bool RemoveCard(ICard card);

    /// <summary>
    /// Check if the card is present in this zone under the rules (CR 702.26b).
    /// </summary>
    bool ContainsCard(ICard card);

    /// <summary>
    /// Get a defensive copy of the cards present in this zone under the rules (CR 702.26b).
    /// </summary>
    IEnumerable<ICard> GetCards();

    /// <summary>
    /// Read-only view of cards present under the rules, in zone order
    /// (CR 702.26b). The ordinary zone returns its existing list. Use the
    /// view until the next membership or phased-status change, then read it
    /// again. The default implementation returns a defensive copy.
    /// </summary>
    IReadOnlyList<ICard> CardsView => GetCards().ToList();

    /// <summary>
    /// Zone membership for game maintenance (CR 702.26d,k, 800.4a). Includes
    /// phased-out permanents in their retained order. Library probes still
    /// see their own projection. Ordinary rules should use <see cref="CardsView"/>.
    /// </summary>
    internal IReadOnlyList<ICard> RetainedCardsView => CardsView;

    /// <summary>
    /// Clear all cards from this zone.
    /// </summary>
    void Clear();

    /// <summary>
    /// Insert a card at a specific index. Used for "put on top of
    /// library" (index 0) and similar ordered-zone effects. Default
    /// implementation appends to the end; ordered zones (Library,
    /// Stack) override.
    /// </summary>
    void InsertCardAt(int index, ICard card)
    {
        AddCard(card);
    }

    /// <summary>
    /// CR 701.20 — randomize the order of cards in this zone in place.
    /// Used for library shuffles after search effects (CR 701.20a) and
    /// for the initial pre-game library shuffle (CR 103.1). The
    /// supplied <see cref="GameRandom"/> drives Fisher-Yates so
    /// deterministic replay is preserved when callers thread a seeded
    /// RNG.
    ///
    /// Default implementation is a no-op for zones whose order is not
    /// meaningful (Battlefield, Hand viewed by owner, Graveyard — the
    /// latter is ordered but is never "shuffled" by any rule). Ordered
    /// zones with hidden information (Library) override.
    /// </summary>
    void Shuffle(GameRandom random)
    {
        // No-op default: most zones are not order-sensitive.
    }
}
