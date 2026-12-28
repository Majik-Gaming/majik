using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Which creature a bot taps to station (CR 702.184a), and whether it stations at all, shared by every bot.
/// <list type="bullet">
///   <item>Only while a station symbol is above the charge counters, and only a creature with power.</item>
///   <item>Before combat, a creature that cannot attack this turn, or one the permanent makes up for: it becomes a
///   creature that can attack now with at least that much power.</item>
///   <item>Never a creature needed as a blocker to stay alive. A tapped creature does not block, and an opponent's
///   tapped creatures untap before they attack.</item>
///   <item>The weakest that reaches the next symbol, otherwise the strongest.</item>
/// </list>
/// </summary>
internal static class StationPolicy
{
    /// <summary>The permanent <paramref name="ability"/> stations; null for every other ability.</summary>
    internal static Permanent? ShipOf(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent ship } && Station.Is(frame)
            ? ship
            : null;

    /// <summary>The creature <paramref name="ability"/> of <paramref name="ship"/> would be paid with now; null when
    /// it is not worth activating.</summary>
    internal static Permanent? Payer(Permanent ship, IActivatedAbility ability, GameContext game) =>
        ability.Costs.OfType<Majik.Core.Costs.ITapChoiceCost>().FirstOrDefault() is { } tap
            ? Pick(ship, game, tap.EligibleToTap(game.Self))
            : null;

    /// <summary>The creature of <paramref name="eligible"/> to tap for <paramref name="ship"/>; null for none.</summary>
    internal static Permanent? Pick(Permanent ship, GameContext game, IEnumerable<Permanent> eligible)
    {
        var counters = ship.Counters.Count(CounterType.Charge);
        if (NextSymbol(ship, counters) is not { } next) return null;

        var self = game.Self;
        var effects = self.Game?.Services.Effects;
        // Station is a sorcery (CR 702.184a): a main phase of the bot's own turn, before or after its combat.
        var beforeCombat = game.CombatStillAhead;
        var candidates = eligible.Where(p => p.GetEffectivePower() > 0 && !NeededToBlock(p, game, effects))
            .OrderBy(p => p.GetEffectivePower())
            .ToList();
        var free = beforeCombat
            ? candidates.Where(p => CombatDeclarationRules.AttackerReason(p, self, effects) is not null).ToList()
            : candidates;

        return free.FirstOrDefault(p => counters + p.GetEffectivePower() >= next)
            // Each of these reaches the creature symbol, so the next one too.
            ?? (beforeCombat ? candidates.Except(free).FirstOrDefault(p => AttacksInstead(ship, counters, p)) : null)
            ?? free.LastOrDefault();
    }

    // The lowest station symbol above the counters.
    internal static int? NextSymbol(Permanent ship, int counters)
    {
        int? next = null;
        foreach (var ability in ship.Abilities)
        {
            var symbol = ability switch
            {
                ConditionalSelfGrant grant => grant.ChargeThreshold,
                StationCreatureMarker creature => creature.Counters,
                _ => null,
            };
            if (symbol > counters && !(symbol >= next)) next = symbol;
        }
        return next;
    }

    internal static int EntryChargeValue(Permanent ship, int charge)
    {
        if (charge <= 0 || NextSymbol(ship, 0) is not { } first) return 0;
        var bestPower = 0;
        var flight = false;
        foreach (var ability in ship.Abilities)
        {
            if (ability is StationCreatureMarker creature && creature.Counters <= charge)
                bestPower = Math.Max(bestPower, creature.Power);
            if (ability is ConditionalSelfGrant { Ability: KeywordAbility { Keyword: "Flying" } } grant
                && grant.ChargeThreshold <= charge)
                flight = true;
        }
        return Math.Min(charge, first) + 2 * bestPower + (flight ? 2 : 0);
    }

    // Whether tapping the attacker makes the permanent an attacker at least as strong, this turn.
    private static bool AttacksInstead(Permanent ship, int counters, Permanent attacker)
    {
        if (ship.IsTapped || ship.IsEffectivelyCreature()) return false;
        var after = counters + attacker.GetEffectivePower();
        var creature = ship.Abilities.OfType<StationCreatureMarker>().FirstOrDefault(c => c.Counters <= after);
        return creature is not null && creature.Power >= attacker.GetEffectivePower()
            && (!ship.HasSummoningSickness || CombatAbilities.HasHaste(ship) || GainsHaste(ship, after));
    }

    private static bool GainsHaste(Permanent ship, int counters) =>
        ship.Abilities.Any(a => a is ConditionalSelfGrant { Ability: KeywordAbility { Keyword: "Haste" } } grant
            && grant.ChargeThreshold <= counters);

    // True when the opposing creatures are lethal without this blocker and need not be with it. Each blocker is taken
    // to stop the strongest attacker left. Every opponent has a turn before the bot untaps: with the blocker, each
    // blocker stops one attacker in each of those turns; without it, a blocker is taken to die in its first block.
    private static bool NeededToBlock(Permanent creature, GameContext game, ContinuousEffectsService? effects)
    {
        var self = game.Self;
        var blockers = CombatDeclarationRules.EligibleBlockers(self, effects);
        if (!blockers.Contains(creature)) return false;
        var turns = game.Opponents
            .Select(o => o.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Where(p => p.IsEffectivelyCreature() && !CombatAbilities.HasKeyword(p, "Defender"))
                .Select(p => Math.Max(0, p.GetEffectivePower()))
                .ToList())
            .ToList();
        var life = self.LifeTotal;
        return turns.Sum(attacks => Unblocked(attacks, blockers.Count)) < life
            && Unblocked(turns.SelectMany(attacks => attacks), blockers.Count - 1) >= life;
    }

    private static int Unblocked(IEnumerable<int> attacks, int blockers) =>
        attacks.OrderByDescending(power => power).Skip(blockers).Sum();
}

/// <summary>When a bot that proposes an ability once a turn may propose station again in the same turn: only when the
/// last one was paid, so a refused activation is not repeated and the asking ends with the creatures.</summary>
public sealed class StationRepeat
{
    // The bot's tapped permanents when it last proposed station.
    private int _tapped;

    /// <summary>Notes the proposal; nothing for an ability that is not station.</summary>
    public void Proposed(IActivatedAbility ability, Player self)
    {
        if (StationPolicy.ShipOf(ability) is not null) _tapped = Tapped(self);
    }

    public bool Allows(IActivatedAbility ability, Player self) =>
        StationPolicy.ShipOf(ability) is not null && Tapped(self) > _tapped;

    private static int Tapped(Player self)
    {
        var tapped = 0;
        foreach (var card in self.Zones.Battlefield.CardsView)
            if (card is Permanent { IsTapped: true }) tapped++;
        return tapped;
    }
}
