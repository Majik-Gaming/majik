using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The controller's total life gained this turn (CR 119.3, 608.2h).</summary>
    internal sealed record LifeGainedThisTurn : QuantityDef
    {
        internal override string SourceCountWords => "the amount of life you gained this turn";

        internal override int Evaluate(EffectContext context) => context.Controller.LifeGainedThisTurn;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.LifeGainedThisTurn()";
    }
}
