using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>CR 701.24: shuffle the library using its owner's source and publish one event.</summary>
public static class LibraryShuffle
{
    /// <summary>CR 401.4. Randomize only the arriving cards, then put the whole
    /// graveyard on the bottom as one event (CR 603.2c).</summary>
    internal static ValueTask PutGraveyardOnBottomInRandomOrderAsync(Player player, ResolutionContext context)
    {
        if (player.Zones.Graveyard.Count == 0) return ValueTask.CompletedTask;
        var moves = player.Zones.Graveyard.GetCards()
            .Select(card => new ZoneMove(card, ZoneType.Library) { ExpectedObject = (card as Card)?.Ref })
            .ToArray();
        var zones = ResolvingGame.Zones(context, ZoneServiceRegistry.Get(player)) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        return zones.MoveToRandomLibraryBottomAsync(moves, player, context);
    }

    /// <summary>
    /// Shuffle <paramref name="player"/>'s library and publish a
    /// <see cref="LibraryShuffledEvent"/> tagged with
    /// <paramref name="reason"/> (free-form, used for diagnostics /
    /// replay logs only).
    /// </summary>
    public static void ShuffleLibrary(Player player, string reason) =>
        ShuffleLibrary(player, reason, opening: false);

    /// <summary>CR 701.24b, e. Shuffle with the found card set aside, then put it on top in the same action.</summary>
    internal static void ShufflePuttingOnTop(Player player, string reason, IReadOnlyList<ICard> found) =>
        ShuffleLibrary(player, reason, opening: false, found);

    /// <summary>CR 701.24c/e. The library is shuffled even if the move is replaced or has no card to reorder.</summary>
    internal static async ValueTask<Player?> ShuffleIntoOwnersLibraryAsync(ICard card, ResolutionContext context, string reason)
    {
        if (card.Owner is not { } owner) return null;
        await Fx.MoveToLibraryAsync(card, context).ConfigureAwait(false);
        ShuffleLibrary(owner, reason);
        return owner;
    }

    internal static void ShuffleOpeningLibrary(Player player) =>
        ShuffleLibrary(player, "game-start", opening: true);

    // These effects have their own zone and event semantics. A private game and its simulated copies always
    // shuffle (CR 701.24a); an integer-seeded game still does so only with a source handed in (#6456).
    internal static void ShuffleWithoutEvent(Player player, GameRandom? legacyOverride)
    {
        if (legacyOverride is not null || GameRandomRegistry.RequiresBinding || player.Game is { UsesPrivateRandomness: true })
            player.Zones.Library.Shuffle(GameRandomRegistry.ForLibrary(player, legacyOverride: legacyOverride));
    }

    private static void ShuffleLibrary(Player player, string reason, bool opening, IReadOnlyList<ICard>? found = null)
    {
        if (player is null) return;
        var rng = GameRandomRegistry.ForLibrary(player, opening);
        var lib = player.Zones.Library;
        var countBefore = lib.Count;
        if (found is null || found.Count == 0) lib.Shuffle(rng);
        else if (found is [var only]) ((Zone)lib).ShufflePuttingOnTop(rng, only);
        else ((Zone)lib).ShufflePuttingOnTop(rng, found);

        // CR 401.4, 701.24b. The searcher knows the chosen order after the shuffle clears earlier looks.
        if (found is { Count: > 0 }) HiddenZoneReveals.RememberLibraryOrder(found, player);

        var bus = EventBusRegistry.Get(player);
        bus?.Publish(new LibraryShuffledEvent(player, reason, countBefore));
    }
}
