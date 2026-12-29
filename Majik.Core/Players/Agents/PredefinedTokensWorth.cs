using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Tokens;

namespace Majik.Core.Players.Agents;

/// <summary>Values a fixed batch of predefined tokens for both bots from the public board.</summary>
internal static class PredefinedTokensWorth
{
    internal static int Of(PredefinedToken token, int count, GameContext game, Func<Permanent, bool>? givesUp)
    {
        if (token == PredefinedToken.Clue)
            return Math.Min(count, game.Self.Zones.Library.Count) * (CreatureSacrificeActivationPolicy.PointsPerCard - 2);

        // A future mana source does not by itself justify giving up a permanent.
        if (givesUp is not null && (token == PredefinedToken.Treasure || token == PredefinedToken.Gold))
            return 0;

        return count;
    }

    internal static bool CanTap(ActivatedAbility ability, GameContext game)
    {
        foreach (var cost in ability.Costs)
        {
            if (cost is not ITapChoiceCost tap) continue;
            var eligible = tap.EligibleToTap(game.Self);
            if (game.ActivePlayer == game.Self && game.CombatStillAhead && eligible.Any(card => card.IsEffectivelyCreature()))
                return false;

            // Preserve the blockers that the tap policy keeps for a resolution-time cost, too.
            if (TapCostPolicy.SpareForResolution(game.Self, eligible).Count < tap.Requirement.Count) return false;
        }
        return true;
    }
}
