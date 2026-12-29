using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

internal static class OpponentDamageWorth
{
    internal static int For(GameContext game, ICard source, int amount)
    {
        var preview = game.Self.Game?.Services.Replacements.PreviewDamageSequence(greatest: false);
        var value = 0;
        foreach (var player in game.AllPlayers)
        {
            if (player.HasLost || !ContextOpponents.AreOpposed(game.Self, player)) continue;
            var intent = new DamageIntent(source, amount, TargetPlayer: player);
            var result = preview is null ? intent : preview(intent);
            if (result?.TargetPlayer is { } recipient)
                value += LifeLossWorth.For(game.Self, recipient, result.Amount);
        }
        return value;
    }
}
