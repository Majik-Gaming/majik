using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 608.2h. Count every kind of counter on the source, using its last known battlefield state if it left.</summary>
    internal sealed record AllSourceCounters : QuantityDef
    {
        internal const string Words = "the number of counters on this creature";

        internal override string SourceCountWords => Words;
        internal override int Evaluate(EffectContext context) => context.SourceView.Status.Counters.Total;
        internal override string? SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.AllSourceCounters()";
    }
}
