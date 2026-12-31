using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

internal readonly record struct DepartureForecast(TriggerDef.ObjectLeaves Trigger, Permanent Leaving, Player Watcher,
    bool Optional, bool WatcherSurvives)
{
    internal Player? NamedPlayer => !Trigger.NamesPlayer ? null
        : Trigger.GraveyardOf == TriggerPlayer.APlayer ? Leaving.Owner : Leaving.Controller;

    internal int Amount(QuantityDef quantity) => Math.Max(0, quantity.ForecastFromDeparture(Leaving));
}

internal struct DepartureWatchValue(Player viewer, Player? controller)
{
    private double _points;
    private int _controllerLoss;
    internal int LifeLost { get; private set; }
    internal double Points => LifePayment.IsLethal(viewer, LifeLost) ? -10_000
        : Opposed(controller) && LifePayment.IsLethal(controller, _controllerLoss) ? 10_000 : _points;

    internal static bool DeathLoses(Permanent leaving) => leaving.Controller is { } player
        && player.Game?.Services.Triggers is { HasWatchedDepartures: true } triggers
        && LifePayment.IsLethal(player, triggers.WatchedDeparture(leaving, player).LifeLost);

    internal static bool BlockLoses(Player viewer, Permanent blocker, Permanent attacker)
    {
        if (viewer.Game?.Services.Triggers is not { HasWatchedDepartures: true } triggers) return false;
        var blockerDies = DiesInCombat(blocker, attacker, attacker.CombatDamagePower(),
            BlockKeywordForecast.BlockerToughness(blocker, attacker));
        var attackerDies = DiesInCombat(attacker, blocker, BlockKeywordForecast.BlockerDamage(blocker, attacker),
            attacker.GetEffectiveToughness() - attacker.MarkedDamage);
        if (blockerDies && attackerDies)
        {
            var attackerFirst = StrikesFirst(attacker);
            var blockerFirst = StrikesFirst(blocker);
            if (attackerFirst != blockerFirst)
            {
                blockerDies = attackerFirst;
                attackerDies = blockerFirst;
            }
        }
        if (blockerDies && attackerDies)
            return LifePayment.IsLethal(viewer, triggers.WatchedDeparture(blocker, viewer, attacker).LifeLost);
        return (blockerDies || attackerDies)
            && LifePayment.IsLethal(viewer, triggers.WatchedDeparture(blockerDies ? blocker : attacker, viewer).LifeLost);
    }

    private static bool DiesInCombat(Permanent target, Permanent dealer, int damage, int toughness) =>
        toughness <= 0 || (damage >= toughness || damage > 0 && CombatAbilities.HasDeathtouch(dealer))
            && !CombatAbilities.HasIndestructible(target) && !target.HasRegenerationShield;

    private static bool StrikesFirst(Permanent creature) =>
        CombatAbilities.HasFirstStrike(creature) || CombatAbilities.HasDoubleStrike(creature);

    internal static double RemovalPoints(Permanent target, Player viewer, TargetEffect effect) =>
        viewer.Game?.Services.Triggers is { HasWatchedDepartures: true } triggers
        && (effect.Shrink > 0 && effect.Shrink >= target.GetEffectiveToughness()
            || !target.HasRegenerationShield && !CombatAbilities.HasIndestructible(target)
                && (effect.Destroys || target.IsEffectivelyCreature()
                    && effect.Damage > 0 && effect.Damage >= target.GetEffectiveToughness() - target.MarkedDamage))
            ? triggers.WatchedDeparture(target, viewer).Points : 0;

    internal void Draw(Player? player, int count)
    {
        if (player is not null) Benefit(player, 2 * Math.Min(player.Zones.Library.Count, count));
    }

    private bool Opposed(Player? seat) => seat is not null && ContextOpponents.AreOpposed(viewer, seat);

    internal void Benefit(Player seat, double value) => _points += seat == viewer ? value : Opposed(seat) ? -value : 0;

    internal void Lose(Player? seat, int amount, in DepartureForecast departure)
    {
        if (seat is null || amount <= 0 || departure.Optional && !ContextOpponents.AreOpposed(departure.Watcher, seat)
            || seat.Replacements?.Prohibits(new Effects.LifeLossIntent(seat, amount)) == true) return;
        if (seat == viewer) LifeLost += amount;
        if (seat == controller) _controllerLoss += amount;
        Benefit(seat, -amount);
    }
}
