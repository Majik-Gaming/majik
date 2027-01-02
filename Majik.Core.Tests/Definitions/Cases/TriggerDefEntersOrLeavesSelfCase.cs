using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEntersOrLeavesSelfCase : RecordCase<TriggerDef.EntersOrLeavesSelf>
{
    protected override TriggerDef.EntersOrLeavesSelf Make() => new("this artifact");
}
