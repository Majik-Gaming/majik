using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class MillCase : RecordCase<EffectDef.Mill>
{
    protected override EffectDef.Mill Make() => new(Millers.You, QuantityDef.Of(2));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Mill(Millers.EachPlayer, QuantityDef.Of(2)),
        new EffectDef.Mill(Millers.You, QuantityDef.Of(3)),
    ];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new EffectDef.Mill((Millers)9, QuantityDef.Of(1)),
        () => _ = new EffectDef.Mill(Millers.You, null!),
    ];
}
