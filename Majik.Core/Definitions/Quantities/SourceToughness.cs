using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The resolving ability's source toughness, using its own last known body if necessary (CR 608.2h).</summary>
    internal sealed record SourceToughness(string PrintedReference) : QuantityDef
    {
        internal override string PrintedObjectAmount => PrintedReference == "its" ? ObjectAmountWords.ItsToughness
            : PrintedReference + ObjectAmountWords.ToughnessSuffix;

        internal override string? ObjectAmountSelf => PrintedReference == "its" ? null : PrintedReference;
        internal override TriggerOffer ObjectAmountOffer => TriggerOffer.Source;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.Source is Cards.Card source
            ? Cards.ObjectViews.EntrantBodyOf(source, firing.SourceObject ?? source.Ref).Toughness : null;

        internal override int Evaluate(EffectContext context) =>
            context.Source is { } source
                ? Cards.ObjectViews.EntrantBodyOf(source, context.Resolution.SourceObject ?? source.Ref).Toughness ?? 0 : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.SourceToughness({writer.Self(PrintedReference)})";
    }
}
