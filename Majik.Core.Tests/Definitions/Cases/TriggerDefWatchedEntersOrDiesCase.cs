using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefWatchedEntersOrDiesCase : RecordCase<TriggerDef.WatchedEntersOrDies>
{
    protected override TriggerDef.WatchedEntersOrDies Make() =>
        new(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true);
}
