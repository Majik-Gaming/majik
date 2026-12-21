using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OptionalDiscardDrawCase : RecordCase<EffectDef.OptionalDiscardDraw>
{
    protected override EffectDef.OptionalDiscardDraw Make() => new(new EffectDef.Draw(QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.OptionalDiscardDraw(new EffectDef.Draw(QuantityDef.Of(2)))];
}
