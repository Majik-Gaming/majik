using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 701.17 — Mill. To mill N cards, a player moves the top N cards of
/// their library into their graveyard. If the library has fewer than N
/// cards, the player mills all remaining cards; this alone doesn't cause
/// the player to lose the game (that comes from drawing from an empty
/// library).
/// </summary>
public static class MillAction
{
    /// <summary>
    /// Move up to <paramref name="count"/> cards from the top of
    /// <paramref name="player"/>'s library into their graveyard. Returns
    /// the milled cards an effect can refer to, first milled first: every one
    /// that reached a public zone, the graveyard or wherever a replacement
    /// sent it (CR 701.17c). Read a card's <see cref="ICard.Zone"/> to move it
    /// on, and count only the graveyard for words that name it.
    /// <paramref name="count"/> &lt;= 0 is a no-op returning an empty list.
    /// </summary>
    public static IReadOnlyList<ICard> Apply(Player player, int count)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        if (count <= 0) return Array.Empty<ICard>();

        var toMill = player.Zones.Library.CardsView.Take(count).ToList();
        Services.ZoneService.MoveNonbattlefieldCards(toMill, ZoneType.Graveyard);
        return Announce(player, count, toMill);
    }

    /// <summary>
    /// CR 701.17, 101.4 — each of <paramref name="players"/> mills
    /// <paramref name="count"/> cards, and all the cards move as one event, so
    /// that what watches for "one or more cards" sees them together
    /// (CR 603.2c). Name the players in APNAP order. Each player's mill is then
    /// reported on its own.
    /// </summary>
    public static void ApplyAll(IReadOnlyList<Player> players, int count)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (count <= 0 || players.Count == 0) return;
        var (taken, moves) = Prepare(players, count);
        ZoneService.MoveNonbattlefieldCards(moves);
        AnnounceAll(players, count, taken);
    }

    /// <summary>CR 616.1. Each affected player may order applicable replacements before the batch commits.</summary>
    internal static async ValueTask ApplyAllAsync(IReadOnlyList<Player> players, int count, ResolutionContext context)
    {
        if (count <= 0 || players.Count == 0) return;
        // A detached resolution has no affected-player decision channel.
        if (context.Controller is null)
        {
            ApplyAll(players, count);
            return;
        }
        var (taken, moves) = Prepare(players, count);
        await ZoneService.MoveCardsOfAsync(context.Controller, moves, context).ConfigureAwait(false);
        AnnounceAll(players, count, taken);
    }

    // Each requested number is fixed before any cards move (CR 608.2h, 701.17).
    internal static async ValueTask ApplyVariableBatchAsync(IReadOnlyList<Player> players,
        Func<Player, int> countFor, ResolutionContext context)
    {
        var counts = players.Select(countFor).ToArray();
        var (taken, moves) = Prepare(players, 0, counts);
        if (context.Controller is { } controller)
            await ZoneService.MoveCardsOfAsync(controller, moves, context).ConfigureAwait(false);
        else
            ZoneService.MoveNonbattlefieldCards(moves);
        for (var i = 0; i < players.Count; i++)
            if (counts[i] > 0) Announce(players[i], counts[i], taken[i]);
    }

    /// <summary>As <see cref="ApplyAllAsync"/> for one player, for an instruction that goes on to the milled cards
    /// (CR 701.17c).</summary>
    internal static async ValueTask<IReadOnlyList<ICard>> ApplyAsync(Player player, int count, ResolutionContext context)
    {
        if (count <= 0) return [];
        if (context.Controller is null) return Apply(player, count);
        var (taken, moves) = Prepare([player], count);
        await ZoneService.MoveCardsOfAsync(context.Controller, moves, context).ConfigureAwait(false);
        return Announce(player, count, taken[0]);
    }

    private static (List<ICard>[] Taken, List<ZoneMove> Moves) Prepare(IReadOnlyList<Player> players, int count, int[]? counts = null)
    {
        var taken = new List<ICard>[players.Count];
        var moves = new List<ZoneMove>();
        for (var i = 0; i < players.Count; i++)
        {
            taken[i] = players[i].Zones.Library.CardsView.Take(counts?[i] ?? count).ToList();
            foreach (var card in taken[i]) moves.Add(new ZoneMove(card, ZoneType.Graveyard));
        }
        return (taken, moves);
    }

    private static void AnnounceAll(IReadOnlyList<Player> players, int count, List<ICard>[] taken)
    {
        for (var i = 0; i < players.Count; i++) Announce(players[i], count, taken[i]);
    }

    private static IReadOnlyList<ICard> Announce(Player player, int count, List<ICard> taken)
    {
        var milled = taken.Where(CanBeReferredTo).ToList();

        // CR 701.17b — told to mill more than the library holds, the player
        // mills what is there; the instruction's number is the event's.
        Majik.Core.Events.EventBusRegistry.Get(player)?.Publish(
            new Majik.Core.Events.KeywordActionEvent(KeywordActionFamilies.Mill, player, count, milled));
        return milled;
    }

    // CR 701.17c, 400.2. A milled card is found in the zone it moved to from the library, if that zone is public:
    // one exiled face up instead is still found. One sent to a hand, back into a library or face down is not.
    private static bool CanBeReferredTo(ICard card) => card.Zone switch
    {
        ZoneType.Library or ZoneType.Hand => false,
        ZoneType.Exile => card is not Card { IsExiledFaceDown: true },
        _ => true,
    };
}
