using Majik.Core.CardText;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"The exiled card's power" after "exile a creature card from your graveyard" as an additional cost: the
    /// power the card had as it was given up (CR 118.8, 608.2h). A copy reads the same card (CR 707.10).</summary>
    public sealed record ExiledCardPower : QuantityDef
    {
        internal override int Evaluate(EffectContext context) =>
            context.Resolution.PaidObjects.FirstOrDefault(cost => cost.Action == ObjectCostAction.Exile) is
                { Objects: [var exiled, ..] } ? Math.Max(0, exiled.View.Power) : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.ExiledCardPower()";
    }
}
