using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefTreasureManaSpentOnTriggeringSpellCase
    : RecordCase<ConditionDef.TreasureManaSpentOnTriggeringSpell>
{
    protected override ConditionDef.TreasureManaSpentOnTriggeringSpell Make() => new();

    // CR 603.4: only a cast trigger names a spell.
    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(QuantityDef.Of(1)))
            { If = new ConditionDef.TreasureManaSpentOnTriggeringSpell() }),
    ];
}
