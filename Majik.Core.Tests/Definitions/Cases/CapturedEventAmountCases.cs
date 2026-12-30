using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefPlayerDiscardsCase : RecordCase<TriggerDef.PlayerDiscards>
{
    protected override TriggerDef.PlayerDiscards Make() => new(TriggerPlayer.APlayer);
}

internal sealed class QuantityDefTriggeringEventAmountCase : RecordCase<QuantityDef.TriggeringEventAmount>
{
    protected override QuantityDef.TriggeringEventAmount Make() => new(TriggerAmountKind.Discard);
}
