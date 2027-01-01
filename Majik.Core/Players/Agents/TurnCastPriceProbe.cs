using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Players.Agents;

/// <summary>CR 118.9, 601.2b. The engine bot considers the same turn prices as the priority prompt.</summary>
internal sealed class TurnCastPriceProbe : IAlternativeCostProbe
{
    public IEnumerable<IAlternativeCost> CandidatesFor(ICard card, Player caster, GameContext ctx)
    {
        if (TurnCastPrice.For(card, ctx.AllPlayers, ctx.TurnState) is not { } price
            || TurnCastPrice.Of(price.Spec.Keyword) is not { } row || !row.WindowIsOpen(ctx, caster)) yield break;
        if (card.Zone != Zones.ZoneType.Hand
            && !CastOptions.Permitted(caster, ctx).Any(option => ReferenceEquals(option.Card, card)
                && option.Alternative is PrintedAlternativeCost allowed && allowed.Spec.Equals(price.Spec))) yield break;
        // CR 601.2b. A price that exiles a card names it: the one the hand misses least.
        if (price.Spec.NamedPart is null) yield return price;
        else if (HoldPaidPrice.LeastMissed(caster, card, price) is { } pitched)
            yield return new PrintedAlternativeCost(price.Spec, pitched);
    }
}
