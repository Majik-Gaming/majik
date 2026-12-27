using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 702.157b, 607.2i. A payment belongs to a single instance, even when the prices are identical.</summary>
internal readonly record struct SquadInstance(string PrintedName, int Ordinal, ManaCost Price);

internal readonly record struct SquadPayment(SquadInstance Instance, int Times);

/// <summary>CR 702.157a, 601.2f. The whole announced payment joins the spell's total cost.</summary>
internal sealed record SquadAdditionalCost(SquadPayment Payment) : IAddsManaToTotalCost
{
    public string Description => $"Squad {Payment.Instance.Price.ToBraceString()} ×{Payment.Times}";

    public ManaCost ManaAddedToTotal(Player caster, ICard? spell) => Payment.Instance.Price.TimesFixed(Payment.Times);

    public bool CanPay(Player caster) => true;

    // Mana is paid with the whole bill. BecomeCast retains the decision once the cast commits.
    public bool Pay(Player caster) => true;
}
