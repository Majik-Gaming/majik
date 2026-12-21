using Majik.Core.Cards;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The toughness of the creature named by this firing, as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record TriggeringCreatureToughness : QuantityDef
    {
        internal override int Evaluate(EffectContext context) =>
            context.Resolution.TriggeringObject is { } creature ? ObjectViews.EntrantBodyOf(creature).Toughness ?? 0 : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            "new QuantityDef.TriggeringCreatureToughness()";
    }
}
