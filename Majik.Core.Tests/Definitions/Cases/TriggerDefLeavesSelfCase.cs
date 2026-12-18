using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefLeavesSelfCase : RecordCase<TriggerDef.LeavesSelf>
{
    protected override TriggerDef.LeavesSelf Make() => new TriggerDef.LeavesSelf();
}
