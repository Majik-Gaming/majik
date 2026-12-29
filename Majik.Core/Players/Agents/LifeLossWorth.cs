using Majik.Core.CardData;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

internal static class LifeLossWorth
{
    internal static int ForOpponents(GameContext game, int amount) =>
        game.AllPlayers.Where(p => ContextOpponents.AreOpposed(game.Self, p) && !p.HasLost)
            .Sum(p => For(game.Self, p, amount));

    /// <summary>"Each player loses 1 life" (CR 119.3): what the opponents lose less what the bot loses. Nothing when it would
    /// die of it (CR 704.5a), and at low life only a loss that takes an opponent's last life is worth its own.</summary>
    internal static int ForEveryone(GameContext game, int amount)
    {
        var self = game.Self;
        var selfLoss = self.Replacements?.Prohibits(new LifeLossIntent(self, amount)) == true ? 0 : amount;
        if (OpponentThreat.TakesTheLastLife(self, selfLoss)) return 0;
        var theirs = ForOpponents(game, amount);
        return selfLoss > 0 && LifeLossRule.IsLow(self) && theirs < SacrificeGain.Win ? 0 : theirs - selfLoss;
    }

    internal static int For(Player self, Player player, int amount)
    {
        if (amount <= 0) return 0;
        if (player.HasLost || !ContextOpponents.AreOpposed(self, player)) return -amount;
        if (player.Replacements?.Prohibits(new LifeLossIntent(player, amount)) == true) return 0;
        return OpponentThreat.TakesTheLastLife(player, amount) ? SacrificeGain.Win : amount;
    }
}
