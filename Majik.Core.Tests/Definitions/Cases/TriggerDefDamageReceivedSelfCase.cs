using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefDamageReceivedSelfCase : RecordCase<TriggerDef.DamageReceivedSelf>
{
    protected override TriggerDef.DamageReceivedSelf Make() => new();

    internal override IEnumerable<object> Different() =>
        [new TriggerDef.DamageReceivedSelf("this creature"), new TriggerDef.DamageReceivedSelf(CombatOnly: true)];
}
