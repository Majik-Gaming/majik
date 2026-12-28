using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Players.Agents;

internal static class CombatRace
{
    // CR 119.9, 702.15b. One gain per unblocked lifelink source in each
    // damage step. Estimate just the first combat's life for the race back.
    internal static bool Survives(Player self, IEnumerable<Permanent> attackers, IEnumerable<Permanent> lands, int incoming)
    {
        long life = self.LifeTotal;
        foreach (var creature in attackers) life += Lifelink(self, creature);
        foreach (var creature in lands) life += Lifelink(self, creature);
        return life > incoming;
    }

    private static long Lifelink(Player self, Permanent creature) =>
        CombatAbilities.HasLifelink(creature)
            ? (long)self.PreviewLifeGain(creature.CombatDamagePower()) * (CombatAbilities.HasDoubleStrike(creature) ? 2 : 1)
            : 0;
}
