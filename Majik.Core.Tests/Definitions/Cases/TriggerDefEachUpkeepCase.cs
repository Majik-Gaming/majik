using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEachUpkeepCase : RecordCase<TriggerDef.EachUpkeep>
{
    protected override TriggerDef.EachUpkeep Make() => new();
}
