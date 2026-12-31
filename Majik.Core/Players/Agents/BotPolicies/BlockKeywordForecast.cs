using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Players.Agents;

/// <summary>Forecasts the public power and toughness changes that a block can put on the stack
/// before combat damage (CR 702.23, 702.25).</summary>
internal static partial class BlockKeywordForecast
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
        ForPair(attacker, blocker).BlockToughness(blocker);

    internal static int BlockerDamage(Permanent blocker, Permanent attacker) =>
        ForPair(attacker, blocker).BlockDamage(blocker);

    internal static bool CanChangeCombat(Permanent attacker) =>
        HasPrintedChanges(attacker) || Flanking.InstancesOn(attacker) > 0 || HasRampage(attacker);

    internal static bool CanChangeCombat(IReadOnlyList<Permanent> attackers)
    {
        if (attackers.Count == 0) return false;
        if (HasPrintedChanges(attackers[0])) return true;
        for (var i = 0; i < attackers.Count; i++)
            if (Flanking.InstancesOn(attackers[i]) > 0 || HasRampage(attackers[i])) return true;
        return false;
    }

    private static bool HasRampage(Permanent attacker) => CombatAbilities.KeywordInstances(attacker, Rampage.Keyword) > 0;
}
