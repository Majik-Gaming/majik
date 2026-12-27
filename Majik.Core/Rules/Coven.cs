using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Rules;

internal static class Coven
{
    // CR 107.1b, 207.2c, 613.4. Negative and zero effective powers count.
    internal static bool Holds(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        int? first = null;
        int? second = null;
        var battlefield = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            if (battlefield[i] is not Permanent creature || !ReferenceEquals(creature.Controller, player)
                || !creature.IsEffectivelyCreature()) continue;
            var power = creature.GetEffectivePower();
            if (power == first || power == second) continue;
            if (first is null) first = power;
            else if (second is null) second = power;
            else return true;
        }
        return false;
    }
}
