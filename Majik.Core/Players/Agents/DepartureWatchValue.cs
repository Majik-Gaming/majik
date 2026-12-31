using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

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

    internal void Add(TriggerDef.ObjectLeaves departure, EffectDef effect, Permanent leaving, Player watcher, bool optional,
        bool watcherSurvives)
    {
        if (effect is EffectDef.ReturnFromGraveyard
            { Who: Affected.ArrivedAfterDeparture, To: ReturnTo.Battlefield entry }
            && !leaving.IsToken && leaving.Owner is { HasLost: false } owner && !leaving.IsFaceDown)
            Benefit(entry.UnderOwnersControl ? owner : watcher, 2 + leaving.GetEffectiveManaValue());
        else if (effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController, Amount: var damage })
            Lose(leaving.Controller, Amount(damage, leaving), watcher, optional);
        else if (effect is EffectDef.LoseLife { Who: var loser, Amount: var loss })
            Lose(loser switch
            {
                LifeLosers.ItsController or LifeLosers.ThatCreaturesController => leaving.Controller,
                LifeLosers.ThatPlayer when departure.NamesPlayer => departure.GraveyardOf == TriggerPlayer.APlayer
                    ? leaving.Owner : leaving.Controller,
                LifeLosers.You => watcher,
                _ => null,
            }, Amount(loss, leaving), watcher, optional);
        else
            switch (effect)
            {
                case EffectDef.Draw draw: Benefit(watcher, DrawValue(watcher, draw.Count, leaving)); break;
                case EffectDef.PlayersDraw { Who: Drawers.ObjectController } draw:
                    Benefit(leaving.Controller, DrawValue(leaving.Controller, draw.Count, leaving)); break;
                case EffectDef.PlayersDraw { Who: Drawers.You } draw:
                    Benefit(watcher, DrawValue(watcher, draw.Count, leaving)); break;
                case EffectDef.GainLife { Who: null or Drawers.You } gain:
                    Benefit(watcher, Math.Clamp(Amount(gain.Amount, leaving) * 0.25, 0, 2)); break;
                case EffectDef.PutCounters { Who: Affected.ThisObject } when watcherSurvives:
                    Benefit(watcher, 1); break;
                case EffectDef.CreateCreatureTokens or EffectDef.CreatePredefinedTokens: Benefit(watcher, 2); break;
            }
    }

    private static double DrawValue(Player? player, QuantityDef count, Permanent leaving) =>
        player is null ? 0 : 2 * Math.Min(player.Zones.Library.Count, Amount(count, leaving));

    private bool Opposed(Player? seat) => seat is not null && ContextOpponents.AreOpposed(viewer, seat);

    private void Benefit(Player? seat, double value) => _points += seat == viewer ? value : Opposed(seat) ? -value : 0;

    private void Lose(Player? seat, int amount, Player watcher, bool optional)
    {
        if (seat is null || optional && !ContextOpponents.AreOpposed(watcher, seat)
            || seat.Replacements?.Prohibits(new Effects.LifeLossIntent(seat, amount)) == true) return;
        if (seat == viewer) LifeLost += amount;
        if (seat == controller) _controllerLoss += amount;
        Benefit(seat, -amount);
    }

    private static int Amount(QuantityDef quantity, Permanent leaving) => quantity switch
    {
        QuantityDef.Fixed fixedAmount => fixedAmount.Value,
        QuantityDef.TriggeringCreaturePower => Math.Max(0, leaving.GetEffectivePower()),
        QuantityDef.TriggeringCreatureToughness => Math.Max(0, leaving.GetEffectiveToughness()),
        _ => 0,
    };
}
