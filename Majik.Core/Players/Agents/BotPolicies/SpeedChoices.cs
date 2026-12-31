using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.179d. Value the first achievable speed increase of the active seat's turn.</summary>
internal static class SpeedChoices
{
    internal const double AdvanceValue = 1;

    internal static bool CanAdvance(Player player) => Keywords.SpeedRules.CanAdvanceThisTurn(player);

    internal static bool CanAdvanceWithDamage(Player player, ICard source, Player opponent, int amount)
    {
        if (!CanAdvance(player) || !player.Game!.AreOpponents(player.Id, opponent.Id)) return false;
        return CanAdvanceAfterDamage(opponent, StandingDamageForecast.Arriving(opponent.Replacements, opponent, amount, source));
    }

    internal static bool CanAdvanceAfterDamage(Player opponent, int amount) =>
        amount > 0 && opponent.Replacements?.Prohibits(new LifeLossIntent(opponent, amount)) != true;
}
