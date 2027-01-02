using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A public hand or life total can also be an intervening condition (CR 603.4).</summary>
internal sealed class PlayerCountConditionRow : TriggerConditionRow
{
    internal override string Id => "player-count";
    internal override bool LooksBack => true;
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.PlayerCount;
    internal override TriggerOffer Needs(ConditionDef condition) =>
        condition.AsksTheEventObject ? TriggerOffer.Player : TriggerOffer.None;
}
