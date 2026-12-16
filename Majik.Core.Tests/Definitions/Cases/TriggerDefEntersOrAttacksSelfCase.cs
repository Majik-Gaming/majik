using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefEntersOrAttacksSelfCase : RecordCase<TriggerDef.EntersOrAttacksSelf>
{
    protected override TriggerDef.EntersOrAttacksSelf Make() => new TriggerDef.EntersOrAttacksSelf();
}
