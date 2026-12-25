using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Put +1/+1 counters on the source (CR 122.1a, 201.5).</summary>
internal sealed class SourceCountersRow : TriggerInstructionRow
{
    internal override string Id => "source-counters";
    internal override bool Joins(EffectDef effect) => true;
    internal override TriggerOffer Needs(EffectDef effect) => Changes((effect as EffectDef.PutCounters)?.Who);
    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject, Count: > 0 } put
        && put.Counter == CounterType.PlusOnePlusOne;
}
