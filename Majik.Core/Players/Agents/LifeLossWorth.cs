using Majik.Core.CardData;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

internal static class LifeLossWorth
{
    internal static int ForOpponents(GameContext game, int amount) =>
        game.AllPlayers.Where(p => ContextOpponents.AreOpposed(game.Self, p) && !p.HasLost)
            .Sum(p => For(game.Self, p, amount));

    internal static int For(Player self, Player player, int amount)
    {
        if (amount <= 0) return 0;
        if (player.HasLost || !ContextOpponents.AreOpposed(self, player)) return -amount;
        if (player.Replacements?.Prohibits(new LifeLossIntent(player, amount)) == true) return 0;
        return OpponentThreat.TakesTheLastLife(player, amount) ? SacrificeGain.Win : amount;
    }
}
