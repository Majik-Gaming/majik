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
        var reward = Forecast(blocker, attacker, duel.AttackAssigned(attacker), duel.BlockToughness(blocker) - incoming, combat: true);
        return reward is { } value && blocker.Controller is { } you && DamageEventCombatRisk.CanMatter(you)
            ? value - DamageEventCombatRisk.ForBlock(you, blocker, attacker) : reward;
    }

    internal static double OfSurvivedHit(Permanent recipient, ICard dealer, int hit) =>
        Forecast(recipient, dealer, hit, recipient.GetEffectiveToughness(), combat: false) ?? 0;

    // Null excludes a lethal block from the safe choices. Zero is a surviving creature with no payoff.
    private static double? Forecast(Permanent recipient, ICard dealer, int hit, int toughness, bool combat)
    {
        if (recipient.Controller is not { } you || !CanMatter(you) || !recipient.IsEffectivelyCreature()) return 0;
        if (toughness <= 0) return null;
        if (hit <= 0) return 0;
        var intent = DamageFunnel.IntentFor(recipient, hit, dealer, combat);
        if (intent is null) return 0;
        // CR 614–616, 704.5g–h: account for amplification and prevention before claiming a survivable hit.
        var result = you.Replacements is not { } bus ? intent
            : combat && dealer is Permanent attacker && StandingDamageForecast.Active(you)
                ? bus.PreviewSingleDamage(intent, new(Attacker: attacker, Blocker: recipient), greatest: true)
                : bus.PreviewSingleDamage(intent, greatest: true);
        if (result is not { Amount: > 0 } || result.Target != recipient) return 0;
        if (result.SourceInfo is { MinusCountersToCreatures: true } && result.Amount >= toughness
            || !CombatAbilities.HasIndestructible(recipient)
                && (result.SourceInfo?.Deathtouch == true || result.Amount >= toughness - recipient.MarkedDamage))
            return null;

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
