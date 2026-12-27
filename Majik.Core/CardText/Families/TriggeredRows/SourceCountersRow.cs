using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Put counters on the source (CR 122.1, 201.5). Markers can join a step that counts them.</summary>
internal sealed class SourceCountersRow : TriggerInstructionRow
{
    internal override string Id => "source-counters";
    internal override bool Joins(EffectDef effect) => Matches(effect) || IsMarkerPlacement(effect);

    internal static bool IsMarkerPlacement(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not (null or "it") }, Count: 1 } put
        && CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker };
    internal override TriggerOffer Needs(EffectDef effect) => Changes((effect as EffectDef.PutCounters)?.Who);
    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject, Count: > 0 } put
        && put.Counter == CounterType.PlusOnePlusOne;
}
