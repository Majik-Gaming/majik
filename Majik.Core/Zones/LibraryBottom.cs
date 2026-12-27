using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>
/// CR 401.4, 701.20: "put the rest on the bottom of your library in a random order" (hideaway, CR 702.75a) or
/// "in any order" (Augur of Bolas). The one place the cards of such an instruction are given their
/// order and placed below the rest of the library. Reordering ends the identity of revealed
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
    internal static void PutInRandomOrder(Player owner, IEnumerable<ICard> cards, HiddenZoneReveals.Scope showing, bool bulk = false)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(cards);
        // Filter before consuming randomness. A shuffle or later reveal cannot rejoin this instruction.
        var inLibrary = StillThere(owner, cards, showing);
        if (inLibrary.Count > 1) GameRandomRegistry.ForOrder(owner).Shuffle(inLibrary);
        Place(owner, inLibrary, bulk);
    }

    /// <summary>CR 401.4: the same for "in any order", which <paramref name="owner"/> chooses. The first card of the
    /// answer is the highest of them. One card, or nobody to ask, keeps the order the cards are in.</summary>
    internal static async ValueTask PutInChosenOrderAsync(
        ResolutionContext ctx, Player owner, IEnumerable<ICard> cards, HiddenZoneReveals.Scope showing, bool bulk = false)
    {
        var order = await ChooseOrderAsync(ctx, owner, cards, showing).ConfigureAwait(false);
        ctx.Ct.ThrowIfCancellationRequested();
        if (owner.IsInGame && (ctx.DecisionsOf(owner) is not { } decisions || decisions.IsSeated(owner)))
            Place(owner, StillThere(owner, order, showing), bulk);
    }

    // The placement can be part of an awaited zone event (CR 401.4, 614.6).
    internal static async ValueTask<IReadOnlyList<ICard>> ChooseOrderAsync(
        ResolutionContext ctx, Player owner, IEnumerable<ICard> cards, HiddenZoneReveals.Scope showing)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(cards);
        IReadOnlyList<ICard> order = StillThere(owner, cards, showing);
        if (order.Count > 1 && ctx.DecisionsOf(owner) is { } decisions && decisions.IsSeated(owner))
        {
            order = await decisions.Ask(
                new ChooseOrder<ICard>(owner,
                    new DecisionContext(DecisionReason.ReorderLibrary, "Order the cards put on the bottom of your library")
                    {
                        View = ctx.Game,
                        Intent = BotIntent.LibraryReorder,
                    },
                    order),
                ctx.Ct).ConfigureAwait(false);
        }
        return order;
    }

    private static List<ICard> StillThere(Player owner, IEnumerable<ICard> cards, HiddenZoneReveals.Scope showing) =>
        cards.Where(card => showing.Shows(card) && ReferenceEquals(card.Owner, owner) && card.Zone == ZoneType.Library
            && !ZoneService.BlocksUnownedZoneWrite(card) && InLibrary(owner.Zones.Library, card)).ToList();

    private static bool InLibrary(IZone library, ICard card) =>
        card is Card concrete && library is Zone { HasProjectedCards: false }
            ? ReferenceEquals(concrete.HeldBy, library) : library.ContainsCard(card);

    private static void Place(Player owner, List<ICard> cards, bool bulk)
    {
        if (bulk && cards.Count > 1 && owner.Zones.Library is Zone library)
        {
            library.ReorderToBottom(cards);
            return;
        }

        foreach (var card in cards) owner.Zones.Library.RemoveCard(card);
        foreach (var card in cards) owner.Zones.Library.AddCard(card);
    }
}
