using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The number of times the spell of this firing was kicked (CR 702.33d).</summary>
    internal sealed record TriggeringCastKickerCount : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringAmount ?? 0;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.TriggeringCastKickerCount()";
        internal override TriggerOffer EventAmountOffer => TriggerOffer.CastKickerAmount;
    }
}
