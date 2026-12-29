using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSelfEvolvesCase : RecordCase<TriggerDef.SelfEvolves>
{
    protected override TriggerDef.SelfEvolves Make() => new();
}
