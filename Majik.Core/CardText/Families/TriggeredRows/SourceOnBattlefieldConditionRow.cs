using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The source of an upkeep trigger must still be the same permanent (CR 400.7, 603.4).</summary>
internal sealed class SourceOnBattlefieldConditionRow : TriggerConditionRow
{
    internal override string Id => "source-on-battlefield";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceInZone { Zone: ZoneType.Battlefield };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.Source;
}
