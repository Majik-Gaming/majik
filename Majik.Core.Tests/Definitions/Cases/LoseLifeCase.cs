using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LoseLifeCase : RecordCase<EffectDef.LoseLife>
{
    protected override EffectDef.LoseLife Make() => new(LifeLosers.Target, QuantityDef.Of(2));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(2)),
        new EffectDef.LoseLife(LifeLosers.EachOpponent, QuantityDef.Of(2)),
        new EffectDef.LoseLife(LifeLosers.EachPlayer, QuantityDef.Of(2)),
        new EffectDef.LoseLife(LifeLosers.Target, QuantityDef.Of(3)),
        new EffectDef.LoseLife(LifeLosers.Target, QuantityDef.Of(2), 1),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.LoseLife((LifeLosers)9, QuantityDef.Of(1))),
        Refuse(() => new EffectDef.LoseLife(LifeLosers.You, null!)),
        Refuse(() => new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(1), 1)),
        Refuse(() => new EffectDef.LoseLife(LifeLosers.Target, QuantityDef.Of(1), -1)),
    ];
}
