using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5f — a creature with toughness 0 or less is put into its
/// owner's graveyard; CR 704.5g / 704.5h — a creature with lethal damage, or
/// damage from a deathtouch source, is destroyed. Only the second is
/// destruction: indestructible (CR 702.12b) and destroy replacements
/// (regeneration, CR 701.15; totem armor, CR 614) apply to it and not to the
/// first (#4045).</summary>
public sealed class CreatureDeathCheck : IStateBasedActionCheck
{
    public string Name => "CreatureDeath";

    public void Find(SbaContext ctx)
    {
        var permanents = ctx.Permanents;
        for (var i = 0; i < permanents.Count; i++) FindDeath(permanents[i], ctx);
    }

    private static void FindDeath(Permanent creature, SbaContext ctx)
    {
        if (creature.Zone != ZoneType.Battlefield || !creature.IsEffectivelyCreature()) return;
        // CR 704.5f: a direct move applies even to indestructible creatures.
        if (creature.GetEffectiveToughness() <= 0)
        {
            ctx.Add(new SendToGraveyard(new(creature), $"Creature {creature.Name} died"));
            return;
        }
        if (!creature.HasLethalMarkedDamage() || CombatAbilities.HasIndestructible(creature)
            || IndestructibleGrantRegistry.HasGrantedIndestructible(creature)) return;
        // CR 704.7: lethal and deathtouch damage describe one destruction.
        ctx.Add(new SendToGraveyard(new(creature), $"Creature {creature.Name} died", Destroy: true));
    }
}
