using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The resolving ability's source toughness, using its own last known body if necessary (CR 608.2h).</summary>
    internal sealed record SourceToughness(string PrintedReference) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) =>
            context.Source is { } source
                ? Cards.ObjectViews.EntrantBodyOf(source, context.Resolution.SourceObject ?? source.Ref).Toughness ?? 0 : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.SourceToughness({writer.Self(PrintedReference)})";
    }
}
