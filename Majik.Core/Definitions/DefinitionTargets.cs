using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

internal static class DefinitionTargets
{
    /// <summary>A definition is data shared by every game: a target requirement is the
    /// structured battlefield, stack or graveyard selector of a read line, or the printed phrase read by the engine
    /// (<see cref="TargetSpec.Target"/>). One built from objects already chosen or from a function is refused.</summary>
    public static void RefuseRuntimeBound(Seq<TargetSpec> targets)
    {
        foreach (var spec in targets)
        {
            if (spec.HasConflictingExactCount)
                throw new ArgumentException("An exact X target cannot have another count.", nameof(targets));
            if (spec.Filter is not (ZoneSelector { Zone: Zones.ZoneType.Battlefield } or ZoneSelector { IsOwnedGraveyard: true }
                    or ZoneSelector { Zone: Zones.ZoneType.Graveyard, Filter: ObjectFilter.AnyObject or ObjectFilter.HasCardType }
                    or AnnouncedXSelector { Basis: ZoneSelector { Zone: Zones.ZoneType.Battlefield or Zones.ZoneType.Graveyard } }
                    or GraveyardManaValueSelector { Basis.IsOwnedGraveyard: true }
                    or TriggeringPlayerPermanentSelector or DefendingPlayerPermanentSelector
                    or CastManaValuePermanentSelector or SpellSelector or SpellOrPermanentSelector or StackObjectSelector)
                && !spec.Filter.Equals(Selector.Described(spec.Description)))
                throw new ArgumentException(
                    $"Target requirement \"{spec.Description}\" holds an unsupported selector: a definition needs a typed selector or TargetSpec.Target.",
                    nameof(targets));
        }
    }
}
