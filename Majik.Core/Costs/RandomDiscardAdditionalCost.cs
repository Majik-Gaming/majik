using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Costs;

/// <summary>One cost taking a random sample of the hand that remains after other payments (CR 601.2h).</summary>
internal sealed class RandomDiscardAdditionalCost(int count) : CostWithSource, IAdditionalCost, ICost
{
    internal int Count => count;
    public string Description => count == 1 ? "discard a card at random" : $"discard {count} cards at random";

    internal IReadOnlyList<ICard> Eligible(Player payer) => AdditionalCostHand.Without(payer, CostSource).ToArray();
    public bool SpendsOtherPermanent(object source) => false;
    public bool CanPay(Player caster) => CanPayToCast(caster, CostSource);
    public bool CanPayToCast(Player caster, ICard? spell) => AdditionalCostHand.Without(caster, spell).Count() >= count;

    public bool Pay(Player caster) => PayFromHand(caster);

    internal bool PayFromHand(Player caster)
    {
        var hand = Eligible(caster).ToList();
        if (hand.Count < count) return false;
        DiscardChoice.AtRandomAsCost(caster, hand, count, CostSource);
        return true;
    }

    void ICost.Pay(Player caster)
    {
        if (!PayFromHand(caster))
            throw new Domain.Exceptions.InvalidPlayerActionException($"Cannot pay {Description}.");
    }
}
