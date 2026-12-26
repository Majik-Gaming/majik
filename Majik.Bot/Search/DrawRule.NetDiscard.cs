using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Bot.Search;

/// <summary>A draw that makes the player named discard more than they drew (CR 121.2, 701.9a) is a harm, not a gift: it is
/// for the opponent who loses the most cards by it. Only hand sizes are read, which are public (CR 402.3).</summary>
internal static partial class DrawRule
{
    // A hand no instruction empties, to ask whether the instruction takes more than it gives.
    private const int LargeHand = 1000;

    private static bool CostsCards(IReadOnlyList<EffectDef> effects) => HandAfter(effects, LargeHand) < LargeHand;

    private static int HandAfter(IReadOnlyList<EffectDef> effects, int hand)
    {
        foreach (var effect in effects) hand = effect.HandOfTargetAfter(hand);
        return hand;
    }

    // The card being cast has left the hand by then (CR 601.2a).
    private static int CardsLost(Action action, Player player)
    {
        var hand = player.Zones.Hand.CardsView.Count(card => !ReferenceEquals(card, action.Source));
        return hand - HandAfter(action.Effects, hand);
    }

    /// <summary>Whether naming these players finishes an opponent, has the bot draw for another's loss, or costs its
    /// opponents more cards than itself.</summary>
    private static bool WorthNaming(GameContext ctx, Player self, Action action, IReadOnlyList<Player> targeted, int x, int mine)
    {
        if (mine > 0 && !targeted.Contains(self)) return true;
        var gained = 0;
        foreach (var player in targeted)
        {
            var own = ReferenceEquals(player, self);
            if (!own && Decks(ctx, player, action, targeted, x)) return true;
            gained += own ? -CardsLost(action, player) : CardsLost(action, player);
        }
        return gained > 0;
    }

    /// <summary>The opponent who loses the most cards, the biggest threat among equals; null when nobody, the bot included,
    /// would lose any.</summary>
    private static Player? MostCostly(Player self, Action action, IReadOnlyList<object> ranked)
    {
        Player? most = null;
        foreach (var candidate in ranked)
            if (candidate is Player opponent && (most is null || CardsLost(action, opponent) > CardsLost(action, most)))
                most = opponent;
        return most is not null && CardsLost(action, most) + CardsLost(action, self) > 0 ? most : null;
    }
}
