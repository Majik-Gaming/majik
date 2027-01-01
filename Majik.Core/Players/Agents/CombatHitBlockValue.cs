using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>What a connecting hit costs its defender beyond the damage itself (CR 510.2, 603.2).</summary>
internal static class CombatHitBlockValue
{
    internal readonly record struct Cost(int Points, int Poison);

    internal static Cost For(Player defender, Permanent attacker, int damage, int strikes = 1)
    {
        var other = FromCombatTriggers(defender, attacker, damage, strikes);
        var watched = FromDamageTriggers(defender, attacker, damage);
        return new(other.Points + watched.Points * strikes, other.Poison + watched.Poison * strikes);
    }

    private static Cost FromDamageTriggers(Player defender, Permanent attacker, int damage)
    {
        if (defender.Game?.Services.Triggers.HasWatchedPlayerHits != true) return default;
        var watched = WatchedDamageValue.AfterDamage(defender, attacker, defender, damage);
        return new(int.CreateSaturating(watched.Board), watched.Poison);
    }

    internal static Cost FromCombatTriggers(Player defender, Permanent attacker, int damage, int strikes = 1)
    {
        if (damage <= 0 || defender.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers)
            return default;
        var points = 0;
        var poison = 0;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (CombatHitValue.MatchingFrame(trigger, attacker, defender) is not { } frame
                || trigger.Source is not Permanent { Controller: { } controller } source) continue;
            var hits = frame.OnceEachTurn ? 1 : strikes;
            if (PoisonOf(frame) is > 0 and var given)
                poison += PoisonArriving(defender, given, controller) * hits;
            else points -= CombatHitValue.Value(frame, defender, controller, attacker, defender, source) * hits;
        }
        return new(points, poison);
    }

    internal static int PoisonArriving(Player player, int amount, Player controller) =>
        player.Replacements?.Prohibits(new PlayerCounterAddIntent(player, CounterType.Poison, amount)
            { PutBy = controller, ByEffect = true }) == true ? 0 : amount;

    private static int PoisonOf(Definitions.TriggeredAbilityDef frame) =>
        frame.Effect.CountersPlaced() is { Who: Definitions.Affected.TriggeringPlayer } counters
            && counters.Counter == CounterType.Poison ? counters.Count : 0;

    /// <summary>An ability in the game gives poison counters to the player who is hit. Without one, a forecast of lethal
    /// poison needs no second projection of the combat.</summary>
    internal static bool CanPoison(Player defender)
    {
        if (defender.Game?.Services.Triggers is not { } manager) return false;
        if (manager.HasWatchedPlayerPoison) return true;
        var triggers = manager.CombatForecastTriggers;
        for (var i = 0; i < triggers.Count; i++)
            if (triggers[i].Definition is { } frame && CombatHitValue.Watches(frame) && PoisonOf(frame) > 0) return true;
        return false;
    }

    internal static Cost Unblocked(Player defender, Permanent attacker) =>
        Unblocked(defender, [attacker], includeNativePoison: false).GetValueOrDefault(attacker);

    /// <summary>What each attacker costs unblocked. The counters of infect and toxic arrive with the damage and add to those
    /// of the abilities that watch it (CR 702.90b, 702.164c, 704.5c). A shield that is used up covers the earlier hits only
    /// (CR 615.7).</summary>
    internal static Dictionary<Permanent, Cost> Unblocked(Player defender, IReadOnlyList<Permanent> attackers,
        bool includeNativePoison = true)
    {
        var preview = StandingDamageForecast.Preview(defender, static _ => false, includeSpendable: true);
        var arrivals = new Dictionary<Permanent, (int Count, int Damage, int Points, int Poison)>();
        RecordStep(first: true);
        RecordStep(first: false);
        var costs = new Dictionary<Permanent, Cost>();
        foreach (var (attacker, arrival) in arrivals)
        {
            var other = FromCombatTriggers(defender, attacker, arrival.Damage, arrival.Count);
            costs[attacker] = new(other.Points + arrival.Points, other.Poison + arrival.Poison);
        }
        return costs;

        void RecordStep(bool first)
        {
            foreach (var attacker in attackers)
            {
                if (!CombatAbilities.HasDoubleStrike(attacker) && CombatAbilities.HasFirstStrike(attacker) != first) continue;
                var assigned = attacker.CombatDamagePower();
                var hit = preview?.Invoke(attacker, defender, assigned, attacker, null, wasBlocked: false) ?? (defender, assigned);
                if (hit.Target != defender || hit.Amount <= 0) continue;
                var native = includeNativePoison ? OpponentThreat.HarmOf(attacker, hit.Amount, singleHit: true).Poison : 0;
                var arrival = arrivals.GetValueOrDefault(attacker);
                var watched = FromDamageTriggers(defender, attacker, hit.Amount);
                arrivals[attacker] = (arrival.Count + 1, hit.Amount, arrival.Points + watched.Points,
                    arrival.Poison + native + watched.Poison);
            }
        }
    }
}
