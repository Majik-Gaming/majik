using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"Its power": the creature a cost tapped (CR 702.184a), read as the instruction resolves, or as it last
    /// existed if it is gone (CR 608.2h, 113.7a). A negative power is zero (CR 107.1b), and so is that of a permanent that is
    /// not a creature any more: it has none (CR 208.3).</summary>
    public sealed record TappedCreaturePower : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            var tapped = context.Resolution.PaidObjects.FirstOrDefault(p => p.Action == ObjectCostAction.Tap);
            if (tapped is null || context.Controller.Game is not { } game) return 0;
            var creature = tapped.Objects[0].Object;
            var power = game.TryGet(creature) is Permanent current
                ? current.CurrentCreatureBody().Power : game.LastKnown(creature)?.Status.Power;
            return Math.Max(0, power ?? 0);
        }

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.TappedCreaturePower()";
    }
}
