using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 601.2b and 702.33. One selected kicker; its parts join the ordinary additional costs.</summary>
internal sealed record KickerPayment(ObjectRef Source, int Index, KickerDef Price, int Times = 1) : IAddsManaToTotalCost
{
    public string Description => $"{Price.KeywordName} {Price.ManaText}";

    public ManaCost? ManaAddedToTotal(Player caster, ICard? spell)
    {
        ManaCost? total = null;
        foreach (var part in Price.Costs)
            if (part is CostDef.Mana mana)
            {
                var cost = ManaCost.Parse(mana.Cost);
                if (Times != 1) cost = cost.TimesFixed(Times);
                total = total is null ? cost : total.Combine(cost);
            }
        return total;
    }

    public bool CanPay(Player caster) => Times > 0;
    public bool Pay(Player caster) => true;
}
