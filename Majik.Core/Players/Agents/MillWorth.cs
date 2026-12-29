using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

internal static class MillWorth
{
    internal static int For(Player self, Player player, int amount)
    {
        var library = player.Zones.Library.Count;
        if (player.HasLost || library == 0 || amount <= 0) return 0;
        if (!ContextOpponents.AreOpposed(self, player)) return -1;
        // An empty library is close to a win (CR 704.5b). A small mill rarely merits a card from hand.
        return amount >= library ? 12 : Math.Max(1, (int)(8L * amount / library));
    }

    internal static bool PrefersTie(Player proposed, Player current, int value) => value > 0
        ? proposed.Zones.Library.Count < current.Zones.Library.Count
        : proposed.Zones.Library.Count > current.Zones.Library.Count;

    internal static int ForOpponents(GameContext game, int amount)
    {
        var value = 0;
        foreach (var opponent in game.Opponents)
            value = Math.Max(value, For(game.Self, opponent, amount));
        return value;
    }

    internal static OptionalTriggerPrompt? Offer(EffectDef.Mill mill, EffectContext context, OptionalTriggerPrompt prompt)
    {
        var players = mill.Who.Resolve(context);
        if (players.Count == 0) return null;
        var amount = mill.Count.Evaluate(context);
        // CR 701.17b: choosing to mill one's own cards requires the full amount. Choosing to
        // have another player mill instructs that player, who mills as much as possible.
        if (players.Contains(context.Controller) && context.Controller.Zones.Library.Count < amount)
            return null;
        var helps = players.Any(player => For(context.Controller, player, amount) > 0);
        return prompt with { Intent = helps ? BotIntent.CardAdvantage : BotIntent.BenefitsOpponent };
    }
}
