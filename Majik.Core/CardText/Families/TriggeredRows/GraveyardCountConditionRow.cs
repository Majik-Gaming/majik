using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The same graveyard comparison is asked at the event and at resolution (CR 603.4).</summary>
internal sealed class GraveyardCountConditionRow : TriggerConditionRow
{
    internal override string Id => "graveyard-count";
    internal override bool LooksBack => true;
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.GraveyardCount;
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.None;
}
