using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 702.175b and 607.2i. The printed ability a payment belongs to, even when two instances charge the same mana.</summary>
internal readonly record struct OffspringPayment(string PrintedName, int Instance, ManaCost Cost)
{
    public OffspringAdditionalCost OfferFor(ICard card) => new(card, this);
}

/// <summary>CR 702.175a and 601.2f. One optional Offspring payment in the spell's total cost.</summary>
public sealed class OffspringAdditionalCost : IAddsManaToTotalCost
{
    public OffspringAdditionalCost(ICard card, ManaCost cost, int instance = 0)
        : this(card, new OffspringPayment((card as Card)?.PrintedName
            ?? (card ?? throw new ArgumentNullException(nameof(card))).Name, instance, cost))
    {
    }

    internal OffspringAdditionalCost(ICard card, OffspringPayment payment)
    {
        Card = card ?? throw new ArgumentNullException(nameof(card));
        ArgumentNullException.ThrowIfNull(payment.Cost);
        Payment = payment;
    }

    internal OffspringPayment Payment { get; }
    public ManaCost Cost => Payment.Cost;
    public int Instance => Payment.Instance;

    /// <summary>Rebind the announced cost to this spell's card in another game.</summary>
    public OffspringAdditionalCost ForCard(ICard card) => new(card, Payment);
    public ICard Card { get; }
    public string Description => $"Offspring {Cost}";
    public ManaCost? ManaAddedToTotal(Player caster, ICard? spell) => Cost;

    public bool CanPay(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        return true;
    }

    public bool Pay(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        if (Card is Card concrete) concrete.RecordOffspringPayment(Payment);
        return true;
    }
}
