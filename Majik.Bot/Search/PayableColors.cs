using Majik.Core.Cards;
using Majik.Core.Payments;
using Majik.Core.Players;

namespace Majik.Bot.Search;

internal static class PayableColors
{
    /// <summary>CR 601.2f–h. Forecast the colors of the same proposal the cast will pay.</summary>
    public static int Count(Player self, ICard card, int x)
    {
        var cost = TotalCost.ForCast(card, self, self.Game?.Players, x: x, activePlayer: self.Game?.Services.Effects.ActivePlayer);
        var plan = Payment.Propose(cost, PaymentContext.For(self));
        return plan is null ? 0 : new PaymentPreference(PaymentMeasure.Colors).Count(plan);
    }
}
