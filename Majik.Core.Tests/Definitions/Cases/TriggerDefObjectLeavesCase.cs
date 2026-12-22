using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefObjectLeavesCase : RecordCase<TriggerDef.ObjectLeaves>
{
    protected override TriggerDef.ObjectLeaves Make() => new(TriggerPlayer.You, Majik.Core.Targeting.ObjectFilter.Any, DepartureEvent.Dies);
}
