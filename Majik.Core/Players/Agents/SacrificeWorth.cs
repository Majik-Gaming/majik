using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Players.Agents;

/// <summary>What "sacrifices ... of their choice" takes from the players it names, for both bots. A player gives what
/// is least worth to them (CR 701.21a), so the worth of it is that and never their best, in the points of
/// <see cref="SacrificeTradePolicy"/>. Public information only.</summary>
internal static class SacrificeWorth
{
    /// <summary>The printed number, or one where it is counted as the instruction resolves.</summary>
    internal static int Count(EffectDef.PlayerSacrifices effect) => effect.Count is QuantityDef.Fixed count ? count.Value : 1;

    /// <summary>What <paramref name="victim"/> gives up: nothing with nothing of the kind.</summary>
    internal static int Loss(EffectDef.PlayerSacrifices effect, Player victim)
    {
        var chosen = new List<Permanent>();
        var loss = Take(effect.Matches, Count(effect));
        if (effect.Also is not null) loss += Take(effect.MatchesAlso, 1);
        return loss;

        int Take(Func<Permanent, bool> kind, int many)
        {
            var sum = 0;
            foreach (var permanent in SacrificeChoice.Eligible(victim, permanent => !chosen.Contains(permanent) && kind(permanent)))
            {
                if (many-- <= 0) break;
                chosen.Add(permanent);
                // One that was leaving is no loss, one that comes back with a counter a gain that no bot counts on.
                sum += Math.Max(0, SacrificeTradePolicy.CostOfGivingUp(permanent));
            }
            return sum;
        }
    }

    /// <summary>What <paramref name="named"/> give up between them, seen by <paramref name="self"/>: an opponent's loss
    /// counts for it, its own and a teammate's against it.</summary>
    internal static int Of(EffectDef.PlayerSacrifices effect, Player self, IEnumerable<Player> named)
    {
        var total = 0;
        foreach (var player in named)
        {
            if (player.HasLost) continue;
            var loss = Loss(effect, player);
            total += ContextOpponents.AreOpposed(self, player) ? loss : -loss;
        }
        return total;
    }

    /// <summary>The players an instruction that targets nobody and reads no event names, for <paramref name="you"/>; empty
    /// for any other.</summary>
    internal static IEnumerable<Player> Named(EffectDef.PlayerSacrifices effect, GameContext game, Player you) => effect.Who switch
    {
        Drawers.Each { Group: DamagedPlayers.Each } => game.AllPlayers,
        Drawers.Each => ApnapOrdering.Opponents(game, you),
        Drawers.EachOtherPlayer => game.AllPlayers.Where(player => !ReferenceEquals(player, you)),
        _ => [],
    };
}
