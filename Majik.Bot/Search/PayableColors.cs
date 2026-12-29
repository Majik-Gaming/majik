using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Payments;
using Majik.Core.Players;

namespace Majik.Bot.Search;

internal static class PayableColors
{
    /// <summary>CR 601.2f–h. Forecast the colors of the same proposal the cast will pay. With no proposal (only a
    /// Treasure completes the cost) the colors of the cost's own symbols are spent at least.</summary>
    public static int Count(Player self, ICard card, int x)
    {
        var cost = TotalCost.ForCast(card, self, self.Game?.Players, x: x, activePlayer: self.Game?.Services.Effects.ActivePlayer);
        return Payment.Propose(cost, PaymentContext.For(self)) is { } plan
            ? new PaymentPreference(PaymentMeasure.Colors).Count(plan)
            : ColorChoice.ChoosableColors.Count(color => Payment.Pips(cost.Match, color) > 0);
    }
}
