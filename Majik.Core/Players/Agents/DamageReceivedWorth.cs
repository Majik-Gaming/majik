using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Values a surviving creature's visible damage-received abilities (CR 510.2, 603.2c).</summary>
internal static class DamageReceivedWorth
{
    internal static bool CanMatter(Player seat) => seat.Game?.Services.Triggers.HasDamageReceivedListeners == true;

    internal static double? OfSafeBlock(Permanent blocker, Permanent attacker, int incoming = 0)
    {
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var reward = Worth(blocker, duel.AttackDamage(attacker), duel.BlockToughness(blocker) - incoming,
            CombatAbilities.HasDeathtouch(attacker), CombatAbilities.HasInfect(attacker) || CombatAbilities.HasKeyword(attacker, "Wither"));
        return reward is { } value && blocker.Controller is { } you && DamageEventCombatRisk.CanMatter(you)
            ? value - DamageEventCombatRisk.ForBlock(you, blocker, attacker) : reward;
    }

    internal static double OfSurvivedHit(Permanent recipient, ICard dealer, int hit) =>
        Forecast(recipient, dealer, hit) ?? 0;

    // Null excludes a lethal block from the safe choices. Zero is a surviving creature with no payoff.
    private static double? Forecast(Permanent recipient, ICard dealer, int hit)
    {
        if (recipient.Controller is not { } you || !CanMatter(you) || hit <= 0
            || DamageFunnel.IntentFor(recipient, hit, dealer, combat: false) is not { } intent) return 0;
        var result = you.Replacements is { } bus ? bus.PreviewSingleDamage(intent, greatest: true) : intent;
        return result?.Target == recipient ? Worth(recipient, result.Amount, recipient.GetEffectiveToughness(),
            result.SourceInfo?.Deathtouch == true, result.SourceInfo?.MinusCountersToCreatures == true) : 0;
    }

    private static double? Worth(Permanent recipient, int hit, int toughness, bool deathtouch, bool minusCounters)
    {
        if (recipient.Controller is not { } you || !CanMatter(you) || !recipient.IsEffectivelyCreature()) return 0;
        if (toughness <= 0) return null;
        if (hit <= 0) return 0;
        // CR 704.5f–h: a prevented hit leaves neither marked damage nor counters.
        if (minusCounters && hit >= toughness || !CombatAbilities.HasIndestructible(recipient)
            && (deathtouch || hit >= toughness - recipient.MarkedDamage)) return null;

        var worth = 0.0;
        var abilities = recipient.EffectiveAbilities;
        for (var index = 0; index < abilities.Count; index++)
        {
            if (abilities[index] is not TriggeredAbility
                { Definition: { When: TriggerDef.DamageReceivedSelf, If: null } frame }) continue;

            worth += frame.Effect.SurvivingSourceDamageReward(you);
        }
        return worth;
    }
}
