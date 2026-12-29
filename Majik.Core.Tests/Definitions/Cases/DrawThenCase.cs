using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawThenCase : RecordCase<EffectDef.DrawThen>
{
    protected override EffectDef.DrawThen Make() => new(new EffectDef.Draw(QuantityDef.Of(1)), 1,
        Otherwise: new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 2));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Drawing = new EffectDef.Draw(QuantityDef.Of(3)), MinimumDrawn = 3 },
        Make() with { Then = new EffectDef.TransformSelf(), Otherwise = null },
    ];
}
