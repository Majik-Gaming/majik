using Majik.Core.Counters;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.138c. This replacement applies only to the escaped spell's entry.</summary>
internal sealed record EscapedEntryCountersDef(CounterType Kind, int Count, CounterType? OrKind = null) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Replace<ZoneMoveIntent>(OrKind is { } other
            ? new EscapeEntryCounterChoice(context.Card, Kind, other)
            : EntersWithCountersReplacement.WhenEscaped(context.Card, Kind, Count));
}
