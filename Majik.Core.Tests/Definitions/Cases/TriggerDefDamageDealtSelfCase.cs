using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefDamageDealtSelfCase : RecordCase<TriggerDef.DamageDealtSelf>
{
    protected override TriggerDef.DamageDealtSelf Make() => new();

    internal override IEnumerable<object> Different() =>
        [new TriggerDef.DamageDealtSelf("this creature"), new TriggerDef.DamageDealtSelf(CombatOnly: true)];
}
