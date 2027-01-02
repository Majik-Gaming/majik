using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>The announced number of payments of one printed optional price (CR 601.2b).</summary>
internal sealed record OptionalCastPayment(ObjectRef Source, OptionalCastPriceDef Price, int Times) : IAddsManaToTotalCost
{
    public string Description => Price.Kind == OptionalPriceKind.Bargain
        ? "Bargain (sacrifice an artifact, enchantment, or token)" : OptionalCastPriceFamily.Print(Price);

    public ManaCost? ManaAddedToTotal(Player caster, ICard? spell)
    {
        if (Price.Costs is not [CostDef.Mana mana]) return null;
        var each = ManaCost.Parse(mana.Cost);
        var total = each;
        for (var i = 1; i < Times; i++) total = total.Combine(each);
        return total;
    }

    internal void AddParts(List<IAdditionalCost> additional)
    {
        for (var i = 0; i < Times; i++)
            foreach (var part in Price.Costs)
                if (part is not CostDef.Mana) additional.Add(part.AsAdditionalCost());
    }

    public bool CanPay(Player caster) => true;
    public bool Pay(Player caster) => true;
}
