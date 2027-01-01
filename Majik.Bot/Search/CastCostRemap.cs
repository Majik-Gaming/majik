using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Search;

/// <summary>
/// Moves a cast's kicker (CR 702.33), evoke (CR 702.74) and spectacle (CR 702.137) costs from one game
/// copy to another (live game to search sandbox, or back). Both costs hold card
/// references: a kicker marks the spell it was paid for as kicked, and an evoke
/// that exiles a card names the card to exile. Reusing the other copy's objects
/// would mark or exile a card in the wrong game.
/// </summary>
internal static class CastCostRemap
{
    /// <summary>
    /// The cast of <paramref name="card"/> (in <paramref name="self"/>'s game)
    /// with <paramref name="action"/>'s costs rebound to that game, or null
    /// when a card a cost names is not in <paramref name="self"/>'s hand there.
    /// Other costs are passed through unchanged.
    /// </summary>
    public static PriorityAction.CastSpell? Rebind(
        PriorityAction.CastSpell action, ICard card, Player self, IReadOnlyList<object> targets,
        IReadOnlyList<Player> players)
    {
        var alternative = action.AlternativeCost;
        // CR 601.2b. A turn price belongs to this game and to this cast's object choices.
        if (alternative is PrintedAlternativeCost { Spec.Keyword: { } keyword }
            && TurnCastPrice.Of(keyword) is not null)
        {
            alternative = TurnCastPrice.For(card, players, self.Game?.Services.TurnState);
            if (alternative is null) return null;
        }
        else if (alternative is EvokeAlternativeCost evoke)
        {
            if (evoke.PitchColor is { } color && evoke.ExiledCard is { } exiled)
            {
                var liveExiled = self.Zones.Hand.GetCards().FirstOrDefault(c => c.InstanceId == exiled.InstanceId);
                if (liveExiled is null) return null;
                alternative = new EvokeAlternativeCost(evoke.AlternativeManaCost, color, liveExiled);
            }
            else
            {
                alternative = new EvokeAlternativeCost(evoke.AlternativeManaCost);
            }
        }

        // CR 601.2h — a printed alternative cost holds the objects chosen for
        // one cast in one game: each copy of the game gets its own, unchosen
        // but for the card its offer named.
        else if (alternative is PrintedAlternativeCost printed)
        {
            if (printed.NamedCard is { } named)
            {
                var liveNamed = self.Zones.Hand.GetCards().FirstOrDefault(c => c.InstanceId == named.InstanceId);
                if (liveNamed is null) return null;
                alternative = new PrintedAlternativeCost(printed.Spec, liveNamed);
            }
            else alternative = printed.ForNewCast();
        }

        var additional = action.AdditionalCosts?
            .Select(c => c switch
            {
                KickerAdditionalCost kicker => new KickerAdditionalCost(card, kicker.KickerCost),
                OffspringAdditionalCost offspring => offspring.ForCard(card),
                _ => c,
            })
            .ToList();

        return action with { Card = card, Targets = targets, AlternativeCost = alternative, AdditionalCosts = additional };
    }
}
