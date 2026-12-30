using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The mana value recorded as the one artifact was sacrificed (CR 608.2h, 707.10).</summary>
    internal sealed record SacrificedManaValue : QuantityDef
    {
        internal override int? ForecastOnPayment(Cards.Permanent payment) => payment.GetEffectiveManaValue();

        internal override int Evaluate(EffectContext context) => context.Resolution.FirstSacrificed?.ManaValue ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.SacrificedManaValue()";
    }
}
