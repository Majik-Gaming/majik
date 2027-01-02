using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

internal readonly record struct DepartureForecast(TriggeredAbilityDef Frame, Permanent Leaving, Player Watcher,
    bool Optional, bool WatcherSurvives, Permanent Source, DepartureConditions Conditions)
{
    internal Player? NamedPlayer => Frame.When is not TriggerDef.ObjectLeaves { NamesPlayer: true } trigger ? null
        : trigger.GraveyardOf == TriggerPlayer.APlayer ? Leaving.Owner : Leaving.Controller;

    internal int Amount(QuantityDef quantity) => Math.Max(0, quantity is QuantityDef.SourcePower ? Source.GetEffectivePower() : quantity.ForecastFromDeparture(Leaving));
}

internal struct DepartureWatchValue(Player viewer, Player? controller)
{
    private double _points;
    private int _controllerLoss;
    private bool _opponentCannotDraw;
    private bool _cannotDraw;
    internal int RequiredDraws { get; private set; }
    internal int LifeLost { get; private set; }
    internal bool AddsLethalRisk => LifeLost > 0 || _cannotDraw;
    internal bool LosesGame(int otherLifeLost = 0) =>
        _cannotDraw || LifePayment.IsLethal(viewer, LifeLost + otherLifeLost);
    internal double Points => LosesGame() ? -10_000
        : _opponentCannotDraw || Opposed(controller) && LifePayment.IsLethal(controller, _controllerLoss) ? 10_000 : _points;

    internal static bool DeathLoses(Permanent leaving) => leaving.Controller is { } player
        && player.Game?.Services.Triggers is { HasWatchedDepartures: true } triggers
        && triggers.WatchedDeparture(leaving, player).LosesGame();

    internal static bool SacrificeLoses(Player payer, IReadOnlyList<Permanent> leaving, int lifePaid = 0) =>
        leaving.Count > 0 && payer.Game?.Services.Triggers is { HasWatchedDepartures: true } triggers
        && triggers.WatchedDeparture(leaving, payer).LosesGame(lifePaid);

    internal static bool WorthChumping(Permanent blocker, Player viewer) =>
        viewer.Game is { Services.Triggers.HasWatchedDepartures: true } game
        && game.Services.Triggers.WatchedDeparture(blocker, viewer, exchange: new(Blocker: blocker)).Points
            > SacrificeTradePolicy.GiveUpValue(blocker) + SacrificeSituation.CombatWorth(blocker)
        && !SacrificeSituation.OpensALethalAttack(viewer, game.Players, [blocker]);

    internal static bool BlockLoses(Player viewer, Permanent blocker, Permanent attacker)
    {
        if (viewer.Game?.Services.Triggers is not { HasWatchedDepartures: true } triggers) return false;
        if (triggers.HasDamageDepartures)
        {
            var plan = new BlockPlan([new(blocker, attacker)]);
            var combat = CombatExchangeForecast.Play(viewer, [attacker], plan);
            return triggers.WatchedDeparture(combat.Departures, viewer, combat.EarlyDeaths,
                new(combat.Hits, plan.Blockers)).LosesGame();
        }
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var blockerDies = DiesInCombat(blocker, attacker, duel.AttackDamage(attacker),
            duel.BlockToughness(blocker));
        var attackerDies = DiesInCombat(attacker, blocker, duel.BlockDamage(blocker),
            duel.AttackToughness(attacker));
        if (blockerDies && attackerDies)
        {
            var attackerFirst = duel.Attacker.FirstStrike || StrikesFirst(attacker);
            var blockerFirst = duel.Blocker.FirstStrike || StrikesFirst(blocker);
            if (attackerFirst != blockerFirst)
            {
                blockerDies = attackerFirst;
                attackerDies = blockerFirst;
            }
        }
        if (blockerDies && attackerDies)
            return triggers.WatchedDeparture(blocker, viewer, attacker, new(Blocker: blocker)).LosesGame();
        return (blockerDies || attackerDies)
            && triggers.WatchedDeparture(blockerDies ? blocker : attacker, viewer, exchange: new(Blocker: blocker)).LosesGame();
    }

    internal static bool DiesInCombat(Permanent target, Permanent dealer, int damage, int toughness) =>
        toughness <= 0 || (damage >= toughness - target.MarkedDamage || damage > 0 && CombatAbilities.HasDeathtouch(dealer))
            && !CombatAbilities.HasIndestructible(target) && !target.HasRegenerationShield;

    internal static bool StrikesFirst(Permanent creature) =>
        CombatAbilities.HasFirstStrike(creature) || CombatAbilities.HasDoubleStrike(creature);

    internal static double RemovalPoints(Permanent target, Player viewer, TargetEffect effect) =>
        viewer.Game?.Services.Triggers is { HasWatchedDepartures: true } triggers
        && (effect.Shrink > 0 && effect.Shrink >= target.GetEffectiveToughness()
            || !target.HasRegenerationShield && !CombatAbilities.HasIndestructible(target)
                && (effect.Destroys && !ShieldCounter.Protects(target) || target.IsEffectivelyCreature()
                    && effect.Damage > 0 && effect.Damage >= target.GetEffectiveToughness() - target.MarkedDamage))
            ? triggers.WatchedDeparture(target, viewer).Points : 0;

    internal void Draw(Player? player, int count, bool optional)
    {
        if (player is null || count <= 0) return;
        var already = player == viewer ? RequiredDraws : 0;
        var remaining = player.Zones.Library.Count - already;
        if (count > remaining) count = PairedDrawPolicy.Expected(player, count, already);
        // CR 704.5b. A player may decline a draw that would exhaust their library.
        if (count > remaining)
        {
            if (optional || player.Replacements?.SavesFromEmptyLibrary(player) == true) return;
            _cannotDraw |= player == viewer;
            _opponentCannotDraw |= Opposed(player);
            return;
        }
        if (!optional && player == viewer) RequiredDraws += count;
        Benefit(player, 2 * count);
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
