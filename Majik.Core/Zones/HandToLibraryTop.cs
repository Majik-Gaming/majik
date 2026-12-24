using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>CR 401.4 — "put two cards from your hand on top of your library in any order": the cards, chosen and
/// ordered by their player, move in one event (CR 603.10a).</summary>
internal static class HandToLibraryTop
{
    /// <summary>Put <paramref name="topFirst"/> on top; the first of them ends on top.</summary>
    internal static async ValueTask PutAsync(ResolutionContext ctx, Player player, IReadOnlyList<ICard> topFirst)
    {
        if (topFirst.Count == 0) return;
        // Each is placed on top of those before it, so a card that is replaced elsewhere (a commander, CR 903.9b)
        // leaves the others on top.
        ZoneMove[] moves =
        [
            .. topFirst.Reverse().Select(card => new ZoneMove(card, ZoneType.Library, player) { LibraryIndex = 0 }),
        ];
        // A bare test table has no zone service: a detached one moves the same cards.
        var zones = ZoneServiceRegistry.Get(player) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        await zones.MoveCardsToAsync(moves, ctx).ConfigureAwait(false);
    }
}
