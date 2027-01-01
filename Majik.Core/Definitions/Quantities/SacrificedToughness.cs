using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The paid creature's last toughness (CR 608.2h, 707.10).</summary>
    internal sealed record SacrificedToughness(bool SaysIts = false) : QuantityDef
    {
        internal override string PrintedObjectAmount =>
            SaysIts ? ObjectAmountWords.ItsToughness : ObjectAmountWords.SacrificedCreatureToughness;

        internal override int? ForecastOnPayment(Cards.Permanent payment) => payment.GetEffectiveToughness();

        internal override int Evaluate(EffectContext context) => context.Resolution.FirstSacrificed?.Toughness ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => SaysIts
            ? "new QuantityDef.SacrificedToughness(SaysIts: true)" : "new QuantityDef.SacrificedToughness()";
    }
}
