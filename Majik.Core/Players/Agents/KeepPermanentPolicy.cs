using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Players.Agents;

internal static class KeepPermanentPolicy
{
    internal static bool ShouldPay(PaymentOffer offer, int mana, int discards, int hand, bool hasOther)
    {
        if (offer.AtStake is not ICard permanent) return false;
        if (mana == 0 && permanent is Permanent kept && offer.OtherCosts is [Costs.SacrificeFilteredCost { Resolving: true } price])
            return SacrificeTradePolicy.KeepsPermanent(offer.Payer, kept, price);
        if (mana == 0 && permanent is Permanent keptForReturn && offer.OtherCosts is [Costs.ReturnPermanentYouControlCost { Resolving: true } returned])
            return ReturnPricePolicy.Keeps(offer.Payer, keptForReturn, returned);
        var value = PaymentOfferPolicy.ManaValue(permanent);
        if (discards > 0 && discards == offer.OtherCosts.Count)
            return hand >= discards && mana <= value + 1;
        if (hasOther) return false;
        if (CurrentCharacteristics.HasType(permanent, CardType.Land)) return true;
        return mana <= value + 1
            && !PaymentOfferPolicy.ManaIsWantedForACard(offer.Payer, offer.Mana, mana, minimumWorth: value + 1);
    }
}
