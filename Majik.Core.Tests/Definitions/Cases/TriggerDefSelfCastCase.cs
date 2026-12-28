using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSelfCastCase : RecordCase<TriggerDef.SelfCast>
{
    protected override TriggerDef.SelfCast Make() => new();
}
