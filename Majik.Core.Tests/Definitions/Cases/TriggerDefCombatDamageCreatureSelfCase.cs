using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefCombatDamageCreatureSelfCase : RecordCase<TriggerDef.CombatDamageCreatureSelf>
{
    protected override TriggerDef.CombatDamageCreatureSelf Make() => new("this creature");

    internal override IEnumerable<object> Different() => [new TriggerDef.CombatDamageCreatureSelf("this artifact")];
}
