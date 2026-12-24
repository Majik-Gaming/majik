using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>CR 401.4 — "put two cards from your hand on top of your library in any order": the cards, chosen and
/// ordered by their player, move in one event (CR 603.10a).</summary>
internal static class HandToLibraryTop
{
    /// <summary>Put <paramref name="topFirst"/> on top; the first of them ends on top.</summary>
    internal static async ValueTask PutAsync(ResolutionContext ctx, IReadOnlyList<ICard> topFirst)
    {
        if (topFirst.Count == 0) return;
        var owner = topFirst[0].Owner!;
        ZoneMove[] moves = [.. topFirst.Select((card, index) => new ZoneMove(card, ZoneType.Library) { LibraryIndex = index })];
        var zones = ZoneServiceRegistry.Get(owner) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        await zones.MoveCardsToAsync(moves, ctx).ConfigureAwait(false);
    }
}
