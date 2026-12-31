using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;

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
        if (price.Spec.Keyword == AlternativePriceKeyword.Sneak && !SneakReturnPolicy.Improves(card, price, caster)) yield break;
        yield return price;
    }
}
