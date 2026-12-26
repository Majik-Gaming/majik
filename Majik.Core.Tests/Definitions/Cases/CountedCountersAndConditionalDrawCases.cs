using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPutCountedCountersCase : RecordCase<EffectDef.PutCountedCounters>
{
    protected override EffectDef.PutCountedCounters Make() =>
        new(new Affected.Target(0), CounterType.PlusOnePlusOne, new QuantityDef.TargetPower(0));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.PutCountedCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, QuantityDef.Of(1))];
}

internal sealed class EffectDefConditionalDrawCase : RecordCase<EffectDef.ConditionalDraw>
{
    protected override EffectDef.ConditionalDraw Make() =>
        new(new ConditionDef.YouControlGreatest(CardType.Creature, GreatestMeasure.Power), new EffectDef.Draw(QuantityDef.Of(2)));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.ConditionalDraw(new ConditionDef.YouControlGreatest(CardType.Creature, GreatestMeasure.Power), new EffectDef.Draw(QuantityDef.Of(1)))];
}

internal sealed class ConditionDefYouControlGreatestCase : RecordCase<ConditionDef.YouControlGreatest>
{
    protected override ConditionDef.YouControlGreatest Make() => new(CardType.Artifact, GreatestMeasure.ManaValue);

    internal override IEnumerable<object> Different() =>
    [
        new ConditionDef.YouControlGreatest(CardType.Creature, GreatestMeasure.ManaValue),
        new ConditionDef.YouControlGreatest(CardType.Creature, GreatestMeasure.Power),
    ];
}
