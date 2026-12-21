using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Random;

namespace Majik.Core.Zones;

/// <summary>
/// CR 401.4, 701.20: "put the rest on the bottom of your library in a random order" (hideaway, CR 702.75a;
/// Ancient Stirrings, Impulse-style effects). The one place the cards of such an instruction are given their
/// random order and placed below the rest of the library. Reordering ends the identity of revealed
/// cards (CR 701.20d) without announcing a zone change.
/// </summary>
internal static class LibraryBottom
{
    /// <summary>
    /// Put <paramref name="cards"/>, which are in <paramref name="owner"/>'s library, below every other card in an
    /// order drawn from the game's seeded random source for ordering (<see cref="GameRandomRegistry.ForOrder"/>),
    /// so a game of the same seed, a copy of it and a replay agree. A card not in that library is left alone: an
    /// effect that moved it elsewhere is not undone.
    /// </summary>
    internal static void PutInRandomOrder(Player owner, IEnumerable<ICard> cards, HiddenZoneReveals.Scope showing)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(cards);
        var library = owner.Zones.Library;
        // Filter before consuming randomness. A shuffle or later reveal cannot rejoin this instruction.
        var inLibrary = cards.Where(card => showing.Shows(card) && ReferenceEquals(card.Owner, owner) && card.Zone == ZoneType.Library
            && library.ContainsCard(card)).ToList();
        if (inLibrary.Count == 0) return;
        if (inLibrary.Count > 1) GameRandomRegistry.ForOrder(owner).Shuffle(inLibrary);
        foreach (var card in inLibrary) library.RemoveCard(card);
        foreach (var card in inLibrary) owner.Zones.Library.AddCard(card);
    }
}
