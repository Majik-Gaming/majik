using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefReflexiveCase : RecordCase<TriggerDef.Reflexive>
{
    protected override TriggerDef.Reflexive Make() => new();
}
