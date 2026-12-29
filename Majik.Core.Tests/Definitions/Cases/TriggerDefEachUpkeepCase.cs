using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEachUpkeepCase : RecordCase<TriggerDef.EachUpkeep>
{
    internal override IEnumerable<object> Different() => [new TriggerDef.EachUpkeep(NamesEachPlayer: true)];

    protected override TriggerDef.EachUpkeep Make() => new();
}
