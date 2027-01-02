using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class MillCase : RecordCase<EffectDef.Mill>
{
    protected override EffectDef.Mill Make() => new(new Drawers.You(), QuantityDef.Of(2));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Mill(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(2)),
        new EffectDef.Mill(new Drawers.You(), QuantityDef.Of(3)),
        new EffectDef.Mill(new Drawers.You(), QuantityDef.Of(2), ExplicitYou: true),
        EffectDef.Mill.OpponentsHalfLibrary(),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.Mill(new Drawers.YouAnd(new Drawers.Target(0)), QuantityDef.Of(1))),
        Refuse(() => new EffectDef.Mill(new Drawers.You(), null!)),
        Refuse(() => new EffectDef.Mill(new Drawers.You(), QuantityDef.Of(0)) { HalfLibrary = true }),
    ];
}
