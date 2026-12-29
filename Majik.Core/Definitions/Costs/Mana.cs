using Majik.Core.Costs;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>A mana cost as printed ("{X}{B}", "{0}"); {X} is kept (CR 107.3).</summary>
    public sealed record Mana : CostDef
    {
        public Mana(string cost)
        {
            ArgumentNullException.ThrowIfNull(cost);
            ManaCost.Parse(cost);
            Cost = cost;
        }

        public string Cost { get; }

        internal override ICost Bind(CostContext context) => Primitives.Costs.Mana(Cost);

        internal override (bool Supported, ManaCost? Mana) ResolutionPrice() => (true, ManaCost.Parse(Cost));

        internal override string? ResolutionManaWords(int targetSlot) =>
            CardText.Families.ManaCostFamily.IsFixedCost(Cost) ? Cost : null;
    }
}
