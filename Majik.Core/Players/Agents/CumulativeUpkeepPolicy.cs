using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Players.Agents;

internal static class CumulativeUpkeepPolicy
{
    internal static bool ShouldPay(PaymentOffer offer, int mana, int life, bool hasOther)
    {
        if (offer.AtStake is not Permanent permanent || permanent.Controller != offer.Payer) return false;
        var discards = offer.OtherCosts switch
        {
            [DiscardCardsCost many] => many.CardCount,
            [DiscardFilteredCost filtered] => filtered.Selection.Count,
            [IChooseCardToDiscardCost] => 1,
            _ => 0,
        };
        if (discards == 0)
            return KeepPermanentPolicy.ShouldPay(offer, mana, 0, 0, hasOther)
                && life <= PaymentOfferPolicy.ManaValue(permanent) + 1;

        var hand = offer.Payer.Zones.Hand.Count;
        var worth = PaymentOfferPolicy.ManaValue(permanent);
        return hand >= discards && discards + mana <= worth + 1;
    }
}
