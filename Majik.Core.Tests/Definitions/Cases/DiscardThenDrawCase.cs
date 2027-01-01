using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DiscardThenDrawCase : RecordCase<EffectDef.DiscardThenDraw>
{
    protected override EffectDef.DiscardThenDraw Make() => new(new EffectDef.Draw(QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DiscardThenDraw(new EffectDef.Draw(QuantityDef.Of(2))),
        Make() with { DamagedPlayer = new() },
    ];
}
