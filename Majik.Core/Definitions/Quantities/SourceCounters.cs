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
        /// <summary>Whether the instruction states the count in a trailing where-X clause.</summary>
        internal bool XWording { get; init; }

        internal override string? SourceCountWords => XWording && CounterWords.Of(Counter) is { } word
            ? $"the number of {word.Word} counters on {PrintedReference}" : null;

        internal override int Evaluate(EffectContext context) => context.SourceView.Status.Counters.Count(Counter);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            CounterWords.Of(Counter) is { Kind: CounterWordKind.Marker } || XWording && Counter == CounterType.PlusOnePlusOne
                ? writer.Using("Majik.Core.Counters",
                    $"new QuantityDef.SourceCounters({PutCountersEffectFamily.SourceOf(Counter)}, {writer.Self(PrintedReference)})"
                    + (XWording ? " { XWording = true }" : ""))
                : null;
    }
}
