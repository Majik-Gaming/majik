using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefAttachedCreatureHitsAPlayerCase : RecordCase<TriggerDef.AttachedCreatureHitsAPlayer>
{
    protected override TriggerDef.AttachedCreatureHitsAPlayer Make() => new(Attachment.Enchanted);

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.AttachedCreatureHitsAPlayer(Attachment.Equipped),
        new TriggerDef.AttachedCreatureHitsAPlayer(Attachment.Enchanted, DealtDamage.Any),
        new TriggerDef.AttachedCreatureHitsAPlayer(Attachment.Enchanted, damaged: TriggerPlayer.AnOpponent),
    ];
}
