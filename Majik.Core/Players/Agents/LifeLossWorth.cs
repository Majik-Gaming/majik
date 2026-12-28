using Majik.Core.CardData;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

internal static class LifeLossWorth
{
    internal static int For(Player self, Player player, int amount)
    {
        if (amount <= 0) return 0;
        if (player.HasLost || !ContextOpponents.AreOpposed(self, player)) return -amount;
        if (player.Replacements?.Prohibits(new LifeLossIntent(player, amount)) == true) return 0;
        return amount >= player.LifeTotal ? SacrificeGain.Win : amount;
    }
}
