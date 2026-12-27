using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>Exile one top card at a time, then finish with the first exiled card matching the stop condition
/// (CR 406.2, 608.2c, 614.6). A redirected move may leave the library without exiling a card.</summary>
internal static class ExileFromLibraryUntil
{
    internal static bool Nonland(Card card) => !CurrentCharacteristics.HasType(card, CardType.Land);

    internal static async ValueTask RunAsync(Player player, ResolutionContext resolution, Func<Card, bool> stop,
        Func<Card, ZoneService, ValueTask> complete)
    {
        var zones = ResolvingGame.Zones(resolution, null) ?? player.Game?.Services.Zones;
        if (zones is null) return;

        var library = player.Zones.Library.CardsView;
        while (!player.HasLost && library.Count > 0 && library[0] is Card top)
        {
            await zones.MoveCardAsync(top, ZoneType.Library, ZoneType.Exile, resolution).ConfigureAwait(false);
            if (player.HasLost) return;
            if (top.Zone == ZoneType.Exile && stop(top))
            {
                await complete(top, zones).ConfigureAwait(false);
                return;
            }
            // CR 609.3. The instruction cannot advance when the replacement leaves the top card in place.
            if (library.Count > 0 && ReferenceEquals(library[0], top)) return;
        }
    }
}
