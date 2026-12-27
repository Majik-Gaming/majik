using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSelfCyclesCase : RecordCase<TriggerDef.SelfCycles>
{
    protected override TriggerDef.SelfCycles Make() => new();
}
