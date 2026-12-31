using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 701.61a: exile three cards from your graveyard or sacrifice a Food.</summary>
    public sealed record Forage : CostDef
    {
        internal static ExileGraveyardCards Exiling { get; } = new(3);
        private static Sacrifice GivingUpFood { get; } = new(ObjectFilter.Is(CardSubtype.Food), 1, "a Food");

        internal override string RequiredCastWords() => "forage";

        internal override ICost Bind(CostContext context) =>
            throw new NotSupportedException("This forage payment belongs to a cast (CR 601.2b).");

        internal override IAdditionalCost AsAdditionalCost() =>
            new OneOfAdditionalCost([Exiling.AsAdditionalCost(), GivingUpFood.AsAdditionalCost()],
                manaOption: null, manaIndex: null, description: RequiredCastWords());
    }
}
