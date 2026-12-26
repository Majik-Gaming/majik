using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>Discard the source card from the activating player's hand (CR 601.2h, 602.2b, 701.9a).</summary>
    public sealed record DiscardSelf : CostDef
    {
        internal override ICost Bind(CostContext context) => Primitives.Costs.DiscardSelf(context.Card);
    }
}
