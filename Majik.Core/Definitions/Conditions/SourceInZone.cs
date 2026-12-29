using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 400.7, 603.4, 608.2a. The source must still be the very object that triggered.
    /// For a player's own zone, "your" is the firing's controller (CR 109.5, 400.3).</summary>
    internal sealed record SourceInZone(ZoneType Zone) : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("A source-zone condition requires the firing's source object.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            firing.Source is Card source && SourceIsInZone(source)
            && firing.SourceObject is { } named && TrackedObject.StillNames(source, named)
            && (Zone is not (ZoneType.Graveyard or ZoneType.Hand or ZoneType.Library)
                || firing.Controller.Zones.GetZone(Zone).ContainsCard(source));

        private bool SourceIsInZone(Card source) => Zone switch
        {
            ZoneType.Battlefield => source.IsPresentOnBattlefield,
            _ => source.Zone == Zone,
        };
    }
}
