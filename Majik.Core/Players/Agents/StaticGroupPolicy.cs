using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Static battlefield bonuses that can disappear between combat damage steps (CR 510.4, 611.3b).</summary>
internal static class StaticGroupPolicy
{
    internal static bool ReachesOtherCombatants(ContinuousEffect effect)
    {
        if (effect is not StaticAbilityEffect
            || effect is not IDefinedEffect { Def: { Affects: ZoneSelector { Zone: ZoneType.Battlefield }, Parts: var parts } })
            return false;
        foreach (var part in parts)
            if (part is LayerPart.PtModify or LayerPart.Abilities { Change: AbilityChange.AddAbilities }) return true;
        return false;
    }
}
