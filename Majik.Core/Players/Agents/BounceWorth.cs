using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Forecasts the visible exchange for a return to hand (CR 400.3, 111.8).</summary>
internal static class BounceWorth
{
    internal static int Card(Permanent card, GameContext game)
    {
        var self = game.Self;
        var value = SacrificeTradePolicy.Value(card);
        if (ContextOpponents.AreOpposed(self, card.Controller))
        {
            if (card.Owner == self) return value + 2;
            if (card.IsToken && game.Combat is { CombatDamageDealt: false } combat
                && combat.DefenderOf(card) == self && !combat.IsBlocked(card)
                && OpponentThreat.HarmOf(card, OpponentThreat.AttackDamage(card)).Kills(self)) return value + 20;
            // A free replay of a useful entry offsets the tempo of bouncing the body.
            return card.IsToken ? value : Math.Max(1, value / 2) - 2 * ReturnPricePolicy.ReplayValue(card);
        }
        if (!card.IsToken && card.Owner == self && ReturnToHandActivationPolicy.Threatened(game, self, card)
            && (SacrificeSituation.IsDoomed(card) || SacrificeSituation.IsAboutToBeStolen(card, self)))
            return value + 2;
        return -ReturnPricePolicy.GivingUp(card, self);
    }

    internal static int Target(EffectDef.ReturnToOwnersHand returned, GameContext game, Permanent permanent, Permanent? source)
    {
        var value = Card(permanent, game);
        if (returned.Who is Affected.Target { JoinedSource: not null } && source is not null && source != permanent)
            value += Card(source, game);
        if (returned.WithAuras is not { } filter) return value;
        var scope = new LiveScope(source, game.Self, game.Self.Game?.Services.Effects);
        foreach (var attachment in permanent.Attachments)
            if (LiveDefinition.Matches(filter, scope, attachment)) value += Card(attachment, game);
        return value;
    }

    private static Dictionary<Player, int> ControlledGroups(Affected.Each group, GameContext game)
    {
        var scores = new Dictionary<Player, int>();
        foreach (var seat in game.AllPlayers)
            foreach (var card in seat.Zones.Battlefield.CardsView)
                if (card is Permanent { Controller: { } controller } permanent && group.Includes(permanent, controller))
                    scores[controller] = scores.GetValueOrDefault(controller) + Card(permanent, game);
        return scores;
    }

    internal static int Sweep(Affected.Each group, GameContext game)
    {
        var worth = 0;
        foreach (var seat in game.AllPlayers)
            foreach (var card in seat.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && group.Includes(permanent, game.Self)) worth += Card(permanent, game);
        return worth;
    }

    // Only the best two in the later slot are needed to compare every earlier choice (CR 115.3).
    internal static (object? Target, int Worth) Pair(GameContext game,
        IReadOnlyList<object> first, IReadOnlyList<object> second)
    {
        (Permanent? Card, int Worth) best = (null, int.MinValue / 4);
        var runnerUp = best;
        foreach (var option in second)
        {
            if (option is not Permanent card) continue;
            var score = Card(card, game);
            if (score > best.Worth) (best, runnerUp) = ((card, score), best);
            else if (score > runnerUp.Worth) runnerUp = (card, score);
        }
        (object? Target, int Worth) choice = (null, int.MinValue / 4);
        var sharedWhenLosing = best.Worth < 0 ? new HashSet<object>(second, ReferenceEqualityComparer.Instance) : null;
        foreach (var option in first)
        {
            if (option is not Permanent card || best.Card is null) continue;
            var shared = card == best.Card || sharedWhenLosing?.Contains(card) == true;
            var other = card == best.Card ? runnerUp.Worth : best.Worth;
            var value = Card(card, game) + (shared ? Math.Max(0, other) : other);
            if (value > choice.Worth) choice = (card, value);
        }
        return choice;
    }

    internal static (List<object> Picks, int Worth) Pick(EffectDef.ReturnToOwnersHand returned,
        GameContext game, IReadOnlyList<object> pool, int min, int max, Permanent? source)
    {
        var picks = new List<object>();
        var groups = returned.Who is Affected.ControlledByTarget controlled ? ControlledGroups(controlled.Group, game) : null;
        int Score(object candidate) => candidate switch
        {
            Player player when groups is not null => groups.GetValueOrDefault(player),
            Permanent permanent => Target(returned, game, permanent, source),
            _ => int.MinValue / 4,
        };

        var total = 0;
        if (max == 1)
        {
            object? best = null;
            var worth = int.MinValue;
            foreach (var candidate in pool)
            {
                var score = Score(candidate);
                if (score <= worth) continue;
                (best, worth) = (candidate, score);
            }
            if (best is not null && (min > 0 || worth > 0)) picks.Add(best);
            return (picks, picks.Count == 0 ? 0 : worth);
        }
        // With no ceiling, each profitable target is independent. Printed fixed ceilings are small.
        if (min == 0 && max >= pool.Count)
        {
            foreach (var candidate in pool)
            {
                var worth = Score(candidate);
                if (worth <= 0) continue;
                picks.Add(candidate);
                total += worth;
            }
            return (picks, total);
        }
        var ranked = new List<(object Candidate, int Worth)>();
        foreach (var candidate in pool)
        {
            var worth = Score(candidate);
            if (worth <= 0 && min == 0) continue;
            var index = ranked.Count;
            while (index > 0 && worth > ranked[index - 1].Worth) index--;
            if (index >= max) continue;
            ranked.Insert(index, (candidate, worth));
            if (ranked.Count > max) ranked.RemoveAt(max);
        }
        foreach (var (candidate, worth) in ranked)
        {
            if (picks.Count >= min && worth <= 0) break;
            picks.Add(candidate);
            total += worth;
        }
        return (picks, total);
    }
}
