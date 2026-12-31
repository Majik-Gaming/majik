using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.179d. Value the first achievable speed increase of the active seat's turn.</summary>
internal static class SpeedChoices
{
    internal const double AdvanceValue = 1;

    internal static bool CanAdvance(Player player) => Keywords.SpeedRules.CanAdvanceThisTurn(player);

    internal static bool CanAdvanceWithDamage(Player player, ICard source, Player opponent, int amount) =>
        CanAdvance(player) && player.Game!.AreOpponents(player.Id, opponent.Id)
        && opponent.Replacements?.Lessens(new DamageIntent(source, amount, TargetPlayer: opponent)) != true
        && opponent.Replacements?.Prohibits(new LifeLossIntent(opponent, amount)) != true;
}
