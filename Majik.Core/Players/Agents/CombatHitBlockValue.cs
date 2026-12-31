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
            var counters = frame.Effect.CountersPlaced();
            if (counters is { Who: Definitions.Affected.TriggeringPlayer } && counters.Counter == CounterType.Poison)
            {
                if (defender.Replacements?.Prohibits(new PlayerCounterAddIntent(defender, CounterType.Poison, counters.Count)
                    { PutBy = controller, ByEffect = true }) != true) poison += counters.Count * hits;
            }
            else points -= CombatHitValue.Value(frame, defender, controller, attacker, defender, source) * hits;
        }
        return new(points, poison);
    }

    internal static Cost Unblocked(Player defender, Permanent attacker) =>
        AttackRewardPolicy.CanDealCombatDamage(attacker, defender)
            ? For(defender, attacker, attacker.CombatDamagePower(), CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1)
            : default;
}
