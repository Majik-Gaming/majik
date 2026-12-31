using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

internal static class DefinitionTargets
{
    /// <summary>A definition is data shared by every game: a target requirement is the
    /// structured battlefield, stack or graveyard selector of a read line, or the printed phrase read by the engine
    /// (<see cref="TargetSpec.Target"/>). One built from objects already chosen or from a function is refused.</summary>
    public static void RefuseRuntimeBound(Seq<TargetSpec> targets, EffectDef? effect = null)
    {
        for (var index = 0; index < targets.Count; index++)
        {
            var spec = targets[index];
            if (spec.HasConflictingExactCount)
                throw new ArgumentException("An exact X target cannot have another count.", nameof(targets));
            // CR 303.4c: the reanimation Aura names a creature card in any graveyard.
            if (effect is EffectDef.ReanimateAndAttach { TargetSlot: var slot } && slot == index
                && spec is { Min: 1, Max: 1, Filter: ZoneSelector
                    { Zone: Zones.ZoneType.Graveyard, Filter: ObjectFilter.HasCardType { Type: CardType.Creature } } })
                continue;
            if (spec.Filter is not (ZoneSelector { Zone: Zones.ZoneType.Battlefield } or ZoneSelector { IsOwnedGraveyard: true }
                    or ZoneSelector { Zone: Zones.ZoneType.Graveyard, Graveyard: GraveyardTargetScope.Any, Filter: ObjectFilter.AnyObject }
                    or AnnouncedXSelector { Basis: ZoneSelector { Zone: Zones.ZoneType.Battlefield or Zones.ZoneType.Graveyard } }
                    or GraveyardManaValueSelector { Basis.IsOwnedGraveyard: true }
                    or TriggeringPlayerPermanentSelector or DefendingPlayerPermanentSelector or CombatDamagedPlayerSelector
                    or CastManaValuePermanentSelector or SpellSelector or SpellOrPermanentSelector or StackObjectSelector or DamageTargetExceptSelector)
                && !spec.Filter.Equals(Selector.Described(spec.Description))
                && !(spec.Filter is ZoneSelector { Zone: Zones.ZoneType.Graveyard } && IsLibraryTarget(effect, index))
                && !(spec.Filter is ZoneSelector { IsGraveyard: true } && effect?.ExilesGraveyardTarget(index) == true))
                throw new ArgumentException(
                    $"Target requirement \"{spec.Description}\" holds an unsupported selector: a definition needs a typed selector or TargetSpec.Target.",
                    nameof(targets));
        }
    }

    internal static bool IsLibraryTarget(EffectDef? effect, int slot) =>
        effect is EffectDef.PutIntoLibrary { Who: Affected.Target target } && target.Slot == slot;
}
