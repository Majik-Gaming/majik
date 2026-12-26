using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OptionalHandRedrawCase : RecordCase<EffectDef.OptionalHandRedraw>
{
    protected override EffectDef.OptionalHandRedraw Make() => new(5);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.OptionalHandRedraw(7), new EffectDef.OptionalHandRedraw(5, DiscardIsCost: true)];

    internal override IEnumerable<Action> Refused() => [() => _ = new EffectDef.OptionalHandRedraw(0)];
}
