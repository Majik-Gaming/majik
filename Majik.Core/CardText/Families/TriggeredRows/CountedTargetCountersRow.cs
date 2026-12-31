using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One placement of the full amount on each chosen permanent (CR 122.6).
/// A single slot chooses distinct targets at announcement (CR 115.3, 603.3d).
/// A counted upper bound keeps the existing +1/+1 placement.</summary>
internal sealed class CountedTargetCountersRow : TriggerInstructionRow
{
    internal override string Id => "counted-target-counters";

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters { Who: Affected.Target };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.Target { Distributive: true, JoinedSource: null, Slot: 0 },
        Count: > 0,
        Counter: var counter,
    } && PutCountersEffectFamily.IsBoundedCounter(counter);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.PutCounters put && (FixedBound(put, targets)
            || put is { Count: 1, IsSupport: true } && put.Counter == CounterType.PlusOnePlusOne
                && OptionalBattlefieldSlot(targets) is { } support && SupportCounters.IsAnnouncedTarget(support)
            || OptionalBattlefieldSlot(targets) is { MaximumQuantity: { } maximum }
            && put is { Count: 1, IsSupport: false } && put.Counter == CounterType.PlusOnePlusOne
            && CountQuantityFamily.IsCounted(maximum));

    internal static bool FixedBound(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.PutCounters
        {
            Who: Affected.Target { Slot: 0, Distributive: true, JoinedSource: null }, Count: > 0,
        } put && PutCountersEffectFamily.IsBoundedCounter(put.Counter)
        && OptionalBattlefieldSlot(targets) is
            { Max: >= 1 and <= 10 and var maximum, MaximumQuantity: null, CountIsX: false }
        && (maximum > 1 || put.IsSupport);

    private static TargetSpec? OptionalBattlefieldSlot(IReadOnlyList<TargetSpec> targets) => targets is
        [
            {
                Min: 0, Filter: ZoneSelector { Zone: ZoneType.Battlefield },
                Rules: { DistinctFromRequest: null, ControlledByRequest: null },
            } slot,
        ] ? slot : null;

    internal override bool Joins(EffectDef effect) => false;
}
