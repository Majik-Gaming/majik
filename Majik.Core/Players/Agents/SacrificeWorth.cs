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
    internal static int Loss(EffectDef.PlayerSacrifices effect, Player victim, int? count = null, Permanent? excluded = null) =>
        PossibleLoss(effect, victim, count, excluded) ?? 0;

    // A legal sacrifice can be free, for example a creature with undying and no counter.
    internal static int? PossibleLoss(EffectDef.PlayerSacrifices effect, Player victim, int? count = null,
        Permanent? excluded = null)
    {
        int? total = null;
        foreach (var pick in Picks(effect, victim, count ?? Count(effect), excluded))
            total = total.GetValueOrDefault() + Math.Max(0, SacrificeTradePolicy.CostOfGivingUp(pick));
        return total;
    }

    internal static IEnumerable<Permanent> Picks(EffectDef.PlayerSacrifices effect, Player victim, int count,
        Permanent? excluded = null)
    {
        if (effect.Also is null)
        {
            var eligible = SacrificeChoice.Eligible(victim, excluded is null ? effect.Matches
                : permanent => permanent != excluded && effect.Matches(permanent));
            return eligible.Take(count);
        }

        var kinds = effect.Kinds(count);
        var open = SacrificeChoice.Eligible(victim,
            permanent => permanent != excluded && (effect.Matches(permanent) || effect.MatchesAlso(permanent))).ToList();
        var chosen = new List<Permanent>(kinds.Length);
        for (var i = 0; i < kinds.Length; i++)
        {
            if (SacrificeChoice.CompletingChoices(kinds, i, open) is not [var pick, ..]) continue;
            chosen.Add(pick);
            open.Remove(pick);
        }
        return chosen;
    }

    internal static int OnEntry(EffectDef.PlayerSacrifices effect, GameContext game, ICard card)
    {
        var net = 0;
        foreach (var seat in Named(effect, game, game.Self))
        {
            if (seat.HasLost) continue;
            var loss = PossibleLoss(effect, seat);
            if (loss is null && seat == game.Self && card is Permanent entrant && effect.Matches(entrant))
                loss = SacrificeTradePolicy.CardValue(card) + 2;
            net += ContextOpponents.AreOpposed(game.Self, seat) ? loss.GetValueOrDefault() : -loss.GetValueOrDefault();
        }
        return net;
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
