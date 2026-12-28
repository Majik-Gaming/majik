using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefForbidAttackCase : RecordCase<EffectDef.ForbidAttack>
{
    protected override EffectDef.ForbidAttack Make() => new(new Affected.Target(0),
        AttackedKinds.Player | AttackedKinds.Planeswalker,
        new DurationDef.Conditional([new(DurationObject.Affected, DurationState.HasCounter) { Counter = CounterType.Charge }]),
        Exact: true);
}
