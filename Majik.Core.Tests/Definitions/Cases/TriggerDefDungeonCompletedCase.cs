using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefDungeonCompletedCase : RecordCase<TriggerDef.DungeonCompleted>
{
    protected override TriggerDef.DungeonCompleted Make() => new();
}
