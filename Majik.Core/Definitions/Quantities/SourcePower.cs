using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The power of the ability's source permanent, read as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record SourcePower(string PrintedReference) : QuantityDef
    {
        // The possessive in a source's damage instruction (CR 113.7a, 608.2h).
        internal static SourcePower Its { get; } = new("its");

        internal const string Possessive = ObjectAmountWords.PowerSuffix;
        internal override string SourceCountWords => PrintedObjectAmount;
        internal override string PrintedObjectAmount => PrintedReference == "its" ? ObjectAmountWords.ItsPower : PrintedReference + Possessive;
        internal override string TokenBatchObjectWords => PrintedObjectAmount;
        internal override string? ObjectAmountSelf => PrintedReference == "its" ? null : PrintedReference;
        internal override TriggerOffer ObjectAmountOffer => TriggerOffer.Source;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.Source is Cards.Card source
            ? Cards.ObjectViews.EntrantBodyOf(source, firing.SourceObject ?? source.Ref).Power : null;

        internal override int Evaluate(EffectContext context)
        {
            if (context.Source is not { } source) return 0;
            return Cards.ObjectViews.EntrantBodyOf(source, context.Resolution.SourceObject ?? source.Ref).Power ?? 0;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            this == Its ? "QuantityDef.SourcePower.Its" : $"new QuantityDef.SourcePower({writer.Self(PrintedReference)})";
    }
}
