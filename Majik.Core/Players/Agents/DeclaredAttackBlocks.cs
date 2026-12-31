using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Players.Agents;

/// <summary>Estimates the damage through a defending board and the value lost in bad exchanges (CR 509.1, 510.2).</summary>
internal static class DeclaredAttackBlocks
{
    internal static (int Damage, int Loss) Estimate(IEnumerable<AttackerDeclaration> group,
        IReadOnlyList<Permanent> blockers, Dictionary<Permanent, (int Power, int Toughness)>? changes)
    {
        var attacks = group.Select(declaration =>
        {
            var attacker = declaration.Attacker;
            var change = changes?.GetValueOrDefault(attacker) ?? default;
            var damage = attacker.ActiveEffects?.AssignsByToughness(attacker) == true
                ? attacker.GetEffectiveToughness() + change.Toughness : attacker.GetEffectivePower() + change.Power;
            return (Attacker: attacker, Side: declaration.DefendingPlayerOrPlaneswalker, Damage: damage,
                Toughness: attacker.GetEffectiveToughness() + change.Toughness,
                DoubleStrike: CombatAbilities.HasDoubleStrike(attacker));
        }).OrderByDescending(attack => attack.Damage * (attack.DoubleStrike ? 2 : 1)).ToList();
        var capacity = blockers.Select(blocker => blocker.ActiveEffects is not { } layers ? 1
            : (int)Math.Min(attacks.Count, layers.BlockingCapacity(blocker) ?? attacks.Count)).ToArray();
        var damageThrough = 0;
        var creaturesLost = 0;
        foreach (var (attacker, side, damage, toughness, doubleStrike) in attacks)
        {
            if (toughness <= 0)
            {
                creaturesLost += SacrificeTradePolicy.GiveUpValue(attacker);
                continue;
            }
            var needed = CombatDeclarationRules.MinBlockers(attacker);
            var assigned = Enumerable.Range(0, blockers.Count)
                .Where(i => capacity[i] > 0 && BlockLegality.CanBlock(blockers[i], attacker, null))
                .Select(i => (Index: i, Loss: TradeLoss(attacker, blockers[i], damage, toughness, doubleStrike)))
                .OrderByDescending(block => block.Loss).Take(needed).ToArray();
            if (assigned.Length < needed || CombatDeclarationRules.MaxBlockers(attacker) < needed)
            {
                damageThrough += StandingDamageForecast.Combat(attacker, null, side, Math.Max(0, damage)) * (doubleStrike ? 2 : 1);
                continue;
            }
            foreach (var (index, _) in assigned) capacity[index]--;
            creaturesLost += assigned.Max(block => block.Loss);
        }
        return (damageThrough, creaturesLost);
    }

    // Compare a possible exchange with the same permanent values that govern other trades.
    private static int TradeLoss(Permanent attacker, Permanent blocker, int damage, int toughness, bool doubleStrike)
    {
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var blockDamage = duel.BlockDamage(blocker, toughness);
        var blockToughness = duel.BlockToughness(blocker);
        damage = duel.AttackDamage(attacker, damage, toughness);
        toughness = duel.AttackToughness(attacker, toughness);
        if (blockDamage <= 0 || CombatAbilities.HasIndestructible(attacker)) return 0;
        var blockDouble = CombatAbilities.HasDoubleStrike(blocker);
        var blockFirst = blockDouble || CombatAbilities.HasFirstStrike(blocker);
        var attackFirst = doubleStrike || CombatAbilities.HasFirstStrike(attacker);
        var killsBlockerEarly = attackFirst && Dies(blocker, attacker, damage, blockToughness);
        var killsAttackerEarly = blockFirst && Dies(attacker, blocker, blockDamage, toughness);
        if (!killsAttackerEarly && (killsBlockerEarly
            || !Dies(attacker, blocker, blockDamage * (blockDouble ? 2 : 1), toughness))) return 0;
        var trades = killsBlockerEarly || !killsAttackerEarly
            && Dies(blocker, attacker, damage * (doubleStrike ? 2 : 1), blockToughness);
        return Math.Max(0, SacrificeTradePolicy.GiveUpValue(attacker)
            - (trades ? SacrificeTradePolicy.GiveUpValue(blocker) : 0));
    }

    private static bool Dies(Permanent recipient, Permanent dealer, int damage, int toughness) =>
        !CombatAbilities.HasIndestructible(recipient)
        && (damage + recipient.MarkedDamage >= toughness || damage > 0 && CombatAbilities.HasDeathtouch(dealer));
}
