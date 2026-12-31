using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefRevealTopBatchCase : RecordCase<EffectDef.RevealTopBatch>
{
    protected override EffectDef.RevealTopBatch Make() =>
        new(new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.RevealTopBatch(new EffectDef.GainLife(new QuantityDef.RevealedTopMaxManaValue())),
        Make() with { TakeAfter = true },
        Make() with { ParleySpell = true },
    ];
}

internal sealed class QuantityDefRevealedTopCountCase : RecordCase<QuantityDef.RevealedTopCount>
{
    protected override QuantityDef.RevealedTopCount Make() => new(RevealedTopFilter.Nonland);

    internal override IEnumerable<object> Different() => [new QuantityDef.RevealedTopCount(RevealedTopFilter.Creature)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new QuantityDef.RevealedTopCount((RevealedTopFilter)(-1)))];
}

internal sealed class QuantityDefRevealedTopMaxManaValueCase : RecordCase<QuantityDef.RevealedTopMaxManaValue>
{
    protected override QuantityDef.RevealedTopMaxManaValue Make() => new();

    internal override IEnumerable<object> Different() => [new QuantityDef.RevealedTopMaxManaValue(ForController: true)];
}
