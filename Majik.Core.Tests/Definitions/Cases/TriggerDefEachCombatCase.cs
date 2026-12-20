using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEachCombatCase : RecordCase<TriggerDef.EachCombat>
{
    protected override TriggerDef.EachCombat Make() => new();
}
