using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefGainControlCase : RecordCase<EffectDef.GainControl>
{
    protected override EffectDef.GainControl Make() => new(0);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.GainControl(1), new EffectDef.GainControl(0) { Duration = DurationDef.UntilEndOfTurn },
        new EffectDef.GainControl(0)
        {
            Duration = new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.ControlledByYou)]),
        }];
}
