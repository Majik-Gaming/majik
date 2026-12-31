using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefActionCompletedCase : RecordCase<TriggerDef.ActionCompleted>
{
    protected override TriggerDef.ActionCompleted Make() => new(WatchedAction.ScryOrSurveil);
}
