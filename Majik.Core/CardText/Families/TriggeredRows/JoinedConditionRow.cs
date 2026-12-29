using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The triggering and resolving reads both check the two conditions (CR 603.4).</summary>
internal sealed class JoinedConditionRow : TriggerConditionRow
{
    internal override string Id => "joined-condition";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.Joined { AsksOnlyPlayers: true };
    internal override bool LooksBack => true;
}
