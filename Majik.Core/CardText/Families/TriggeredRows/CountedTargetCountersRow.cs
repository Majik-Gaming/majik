using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One +1/+1 counter on each independently chosen creature, with the upper bound counted
/// at announcement (CR 603.3d, 122.6). The quantity and the legal recipients belong to the target slot.</summary>
internal sealed class CountedTargetCountersRow : TriggerInstructionRow
{
    internal override string Id => "counted-target-counters";

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters { Who: Affected.Target };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.Target { Distributive: true, JoinedSource: null, Slot: 0 },
        Count: 1,
        Counter: var counter,
    } && counter == CounterType.PlusOnePlusOne;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => targets is
    [
        {
            Min: 0, MaximumQuantity: { } maximum,
            Filter: ZoneSelector { Zone: ZoneType.Battlefield },
            Rules: { DistinctFromRequest: null, ControlledByRequest: null },
        },
    ] && CountQuantityFamily.IsCounted(maximum);

    internal override bool Joins(EffectDef effect) => false;
}
