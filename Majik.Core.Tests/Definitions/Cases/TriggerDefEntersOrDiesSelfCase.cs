using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEntersOrDiesSelfCase : RecordCase<TriggerDef.EntersOrDiesSelf>
{
    protected override TriggerDef.EntersOrDiesSelf Make() => new TriggerDef.EntersOrDiesSelf();
}
