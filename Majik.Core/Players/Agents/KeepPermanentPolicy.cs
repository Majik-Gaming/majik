using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

internal static class KeepPermanentPolicy
{
    internal static bool ShouldPay(PaymentOffer offer, int mana, int discards, int hand, bool hasOther)
    {
        if (offer.AtStake is not Card { IsPresentOnBattlefield: true } permanent
            || !ReferenceEquals(permanent.Controller, offer.Payer)) return false;
        var value = PaymentOfferPolicy.PrintedCost(permanent).TotalValue;
        if (discards > 0 && discards == offer.OtherCosts.Count)
            return hand >= discards && mana <= value + 1;
        if (hasOther) return false;
        if (CurrentCharacteristics.HasType(permanent, CardType.Land)) return true;
        return mana <= value + 1
            && !PaymentOfferPolicy.ManaIsWantedForACard(offer.Payer, offer.Mana, mana, minimumWorth: value + 1);
    }
}
