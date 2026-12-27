using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefIfCastDuringOwnMainCase : RecordCase<EffectDef.IfCastDuringOwnMain>
{
    protected override EffectDef.IfCastDuringOwnMain Make() => new(Draw(3), Draw(1));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.IfCastDuringOwnMain(Draw(2), Draw(1)),
        new EffectDef.IfCastDuringOwnMain(Draw(3), Draw(2)),
        new EffectDef.IfCastDuringOwnMain(Draw(3)),
    ];

    private static EffectDef Draw(int count) => new EffectDef.Draw(QuantityDef.Of(count));
}
