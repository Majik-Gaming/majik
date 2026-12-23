using Majik.Core.CardText;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"Its power": the creature a cost tapped (CR 702.184a), read as the instruction resolves, or as it last
    /// existed if it is gone (CR 608.2h, 113.7a). A negative power is zero (CR 107.1b).</summary>
    public sealed record TappedCreaturePower : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            var tapped = context.Resolution.PaidObjects.FirstOrDefault(p => p.Action == ObjectCostAction.Tap);
            return tapped is null ? 0
                : Math.Max(0, context.Controller.Game?.CurrentOrLastKnown(tapped.Objects[0].Object)?.Power ?? 0);
        }

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.TappedCreaturePower()";
    }
}
