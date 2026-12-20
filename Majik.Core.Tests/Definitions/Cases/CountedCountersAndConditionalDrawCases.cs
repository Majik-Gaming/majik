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
        new(new ConditionDef.YouControlGreatestPowerCreature(), new EffectDef.Draw(QuantityDef.Of(2)));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.ConditionalDraw(new ConditionDef.YouControlGreatestPowerCreature(), new EffectDef.Draw(QuantityDef.Of(1)))];
}

internal sealed class ConditionDefYouControlGreatestPowerCreatureCase : RecordCase<ConditionDef.YouControlGreatestPowerCreature>
{
    protected override ConditionDef.YouControlGreatestPowerCreature Make() => new();
}
