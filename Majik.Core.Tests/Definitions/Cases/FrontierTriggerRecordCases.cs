using Majik.Core.Definitions;
using Majik.Core.Mana;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefYourMainPhaseCase : RecordCase<TriggerDef.YourMainPhase>
{
    protected override TriggerDef.YourMainPhase Make() => new();
}

internal sealed class EffectDefAddFixedManaCase : RecordCase<EffectDef.AddFixedMana>
{
    protected override EffectDef.AddFixedMana Make() => new("{G}{G}");
    internal override IEnumerable<object> Different() => [new EffectDef.AddFixedMana("{G}{G}", ManaDuration.Turn)];
}

internal sealed class EffectDefFightTriggeringPermanentCase : RecordCase<EffectDef.FightTriggeringPermanent>
{
    protected override EffectDef.FightTriggeringPermanent Make() => new();
}
