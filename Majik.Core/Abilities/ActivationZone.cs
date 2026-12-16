using Majik.Core.Costs;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 113.6 / 602.1 — the zone an activated ability can be activated from.
/// An object's abilities function only on the battlefield unless the ability
/// itself says otherwise; for an activated ability the cost says so: "Discard
/// this card" (cycling, typecycling, channel, Faerie Macabre; CR 702.29a,
/// 207.2c) works from its owner's hand, and "Exile this card from your
/// graveyard" works from its owner's graveyard; an ability whose cost does not
/// say so declares its zone (<see cref="ActivatedAbility.ActivatedFrom"/>:
/// unearth, Squee's reanimation). The costs themselves can only
/// be paid from that zone. The offer and command translation use it to find
/// candidates, and <see cref="Rules.ActivationPermission"/> judges the zone.
/// </summary>
public static class ActivationZone
{
    /// <summary>The zone <paramref name="ability"/> is activated from.</summary>
    public static ZoneType Of(IActivatedAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        if (ability is ActivatedAbility { ActivatedFrom: { } printed }) return printed;
        foreach (var cost in ability.Costs)
        {
            if (cost is DiscardSelfCost or RevealSelfFromHandCost) return ZoneType.Hand;
            if (cost is ExileSelfFromGraveyardCost) return ZoneType.Graveyard;
        }
        return ZoneType.Battlefield;
    }

    /// <summary>The zone the mana ability <paramref name="ability"/> is activated from: the battlefield unless
    /// it declares another (<see cref="ManaAbility.ActivatedFrom"/>).</summary>
    public static ZoneType Of(IManaAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return Effects.DampingSphereCappedManaAbility.Unwrap(ability) is ManaAbility { ActivatedFrom: { } declared }
            ? declared : ZoneType.Battlefield;
    }

    /// <summary>CR 113.6 — whether the mana ability <paramref name="ability"/> works while its card is in
    /// <paramref name="zone"/>.</summary>
    internal static bool WorksFrom(IManaAbility ability, ZoneType zone) => Of(ability) == zone;

    /// <summary>CR 113.6 — whether <paramref name="ability"/> can be activated
    /// while its card is in <paramref name="zone"/>: the zone it is activated
    /// from, or the second one an ability names (commander ninjutsu: the hand
    /// and the command zone, CR 702.49d).</summary>
    public static bool WorksFrom(IActivatedAbility ability, ZoneType zone) =>
        Of(ability) == zone || (ability is ActivatedAbility { AlsoActivatedFrom: { } also } && also == zone);

    /// <summary>True when <paramref name="ability"/> is activated from the hand or a graveyard.</summary>
    public static bool IsOffBattlefield(IActivatedAbility ability) => Of(ability) != ZoneType.Battlefield;
}
