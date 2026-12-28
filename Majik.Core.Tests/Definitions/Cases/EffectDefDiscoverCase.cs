using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefDiscoverCase : RecordCase<EffectDef.Discover>
{
    protected override EffectDef.Discover Make() => new(new QuantityDef.Fixed(10));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Discover(new QuantityDef.Fixed(1)),
        new EffectDef.Discover(new QuantityDef.Fixed(10), new EffectDef.Draw(QuantityDef.Of(1))),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.Discover(new QuantityDef.Fixed(-1))),
        Refuse(() => new EffectDef.Discover(null!)),
        Refuse(() => new EffectDef.Discover(QuantityDef.Of(10), null!)),
    ];
}
