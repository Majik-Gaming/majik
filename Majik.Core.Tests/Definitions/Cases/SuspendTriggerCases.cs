using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SuspendEventCase : RecordCase<TriggerDef.SuspendEvent>
{
    protected override TriggerDef.SuspendEvent Make() => new(SuspendTrigger.Upkeep);

    internal override IEnumerable<object> Different() => [new TriggerDef.SuspendEvent(SuspendTrigger.LastCounter)];
}

internal sealed class ResolveSuspendCase : RecordCase<EffectDef.ResolveSuspend>
{
    protected override EffectDef.ResolveSuspend Make() => new(SuspendTrigger.LastCounter);

    internal override IEnumerable<object> Different() => [new EffectDef.ResolveSuspend(SuspendTrigger.Upkeep)];
}

internal sealed class SuspendObjectCase : RecordCase<ConditionDef.SuspendObject>
{
    protected override ConditionDef.SuspendObject Make() => new(NeedsCounter: true);

    internal override IEnumerable<object> Different() => [new ConditionDef.SuspendObject(NeedsCounter: false)];
}
