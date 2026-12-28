using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefWatchedEntersOrAttacksCase : RecordCase<TriggerDef.WatchedEntersOrAttacks>
{
    protected override TriggerDef.WatchedEntersOrAttacks Make() =>
        new(TriggerPlayer.You, new ObjectFilter.IsCommander());
}
