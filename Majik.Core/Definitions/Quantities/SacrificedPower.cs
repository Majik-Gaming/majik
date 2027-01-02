using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The first sacrifice payment's permanent power, as it last existed (CR 608.2h).</summary>
    public sealed record SacrificedPower : QuantityDef
    {
        internal override string TokenBatchObjectWords => CardText.Families.ObjectAmountWords.SacrificedCreaturePower;

        internal override int? ForecastOnPayment(Cards.Permanent payment) => payment.GetEffectivePower();

        internal override int Evaluate(EffectContext context) => context.Resolution.FirstSacrificed?.Power ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.SacrificedPower()";
    }
}
