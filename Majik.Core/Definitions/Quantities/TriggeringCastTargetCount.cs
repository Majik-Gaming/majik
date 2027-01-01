using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The number chosen at the cast that caused this firing (CR 115.9a, 601.2c, 603.2c).</summary>
    internal sealed record TriggeringCastTargetCount : QuantityDef
    {
        internal override bool ReadsFiringAmount => true;

        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringAmount ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.TriggeringCastTargetCount()";

        internal override TriggerOffer EventAmountOffer => TriggerOffer.CastTargetCountAmount;
    }
}
