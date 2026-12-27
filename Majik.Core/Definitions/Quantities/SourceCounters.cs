using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>A named counter on the source, counted during resolution, after any previous instruction (CR 608.2c,
    /// 608.2h, 614.16). A departed source is read from its last known battlefield state.</summary>
    internal sealed record SourceCounters(CounterType Counter, string PrintedReference) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => context.SourceView.Status.Counters.Count(Counter);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            CounterWords.Of(Counter) is { Kind: CounterWordKind.Marker }
                ? writer.Using("Majik.Core.Counters",
                    $"new QuantityDef.SourceCounters({PutCountersEffectFamily.SourceOf(Counter)}, {writer.Self(PrintedReference)})")
                : null;
    }
}
