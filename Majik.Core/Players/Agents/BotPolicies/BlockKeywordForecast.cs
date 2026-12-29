using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Players.Agents;

/// <summary>Forecasts the public power and toughness changes that a block can put on the stack
/// before combat damage (CR 702.23, 702.25).</summary>
internal static class BlockKeywordForecast
{
    internal static int FlankingLoss(Permanent attacker, Permanent blocker)
    {
        var instances = Flanking.InstancesOn(attacker);
        return instances == 0 || CombatAbilities.HasKeyword(blocker, Flanking.Keyword) ? 0 : instances;
    }

    internal static int RampageBonus(Permanent attacker, int blockers) =>
        blockers > 1 && CombatAbilities.KeywordInstances(attacker, Rampage.Keyword) > 0
            ? Rampage.Bonus(CombatAbilities.KeywordValues(attacker, Rampage.Keyword).Sum(value => (long)value), blockers)
            : 0;

    internal static int BlockerToughness(Permanent blocker, Permanent attacker) =>
        blocker.GetEffectiveToughness() - FlankingLoss(attacker, blocker);

    internal static int BlockerDamage(Permanent blocker, Permanent attacker)
    {
        var loss = FlankingLoss(attacker, blocker);
        return loss > 0 && blocker.GetEffectiveToughness() <= loss ? 0 : Math.Max(0, blocker.CombatDamagePower() - loss);
    }

    internal static bool CanChangeCombat(Permanent attacker) =>
        Flanking.InstancesOn(attacker) > 0 || CombatAbilities.KeywordInstances(attacker, Rampage.Keyword) > 0;
}
