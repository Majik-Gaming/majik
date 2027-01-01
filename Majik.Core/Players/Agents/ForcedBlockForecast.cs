using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The fights a player could force on their own turn by making creatures block (CR 509.1c). Each is played
/// out with the usual combat forecast, and only one that the attacker wins counts. One instance serves one decision:
/// it reads each side once and plays at most <see cref="MostForecasts"/> fights, however large the boards are.</summary>
internal sealed class ForcedBlockForecast
{
    private const int MostForecasts = 16;

    internal readonly record struct Fight(Permanent? Attacker, Permanent? Blocker, int Worth);

    private readonly GameContext _game;
    private readonly ContinuousEffectsService _effects;
    private readonly AttackRestrictionRegistry _costs;
    private readonly IReadOnlyList<Permanent> _able;
    private readonly AttackRequest? _declaration;
    private readonly Dictionary<Permanent, Body> _bodies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Player, IReadOnlyList<Permanent>> _blockers = [];
    private int _left = MostForecasts;

    private readonly record struct Body(int Damage, int Toughness, bool Deathtouch);

    private ForcedBlockForecast(GameContext game, Game.Game live)
    {
        _game = game;
        _effects = live.Services.Effects;
        _costs = live.Services.AttackRestrictions;
        if (game.CurrentPhase == StepStateType.PreCombatMain)
        {
            _able = CombatDeclarationRules.EligibleAttackers(game.Self, game.AllPlayers, _effects);
            _declaration = new AttackRequest(game.Self, _able, game.AllPlayers, _effects, _costs);
        }
        else
            _able = [.. CombatStatus.AttackingCreatures(game.Self)];
    }

    /// <summary>Null when no block of this turn is still to come, or it isn't the player's own turn.</summary>
    internal static ForcedBlockForecast? For(GameContext game) =>
        game.ActivePlayer == game.Self && game.Self.Game is { } live && game.Combat is not { BlockersDeclared: true }
            && game.CurrentPhase is StepStateType.PreCombatMain or StepStateType.DeclareAttackers
            ? new(game, live) : null;

    /// <summary>The most valuable of <paramref name="blockers"/> that one of <paramref name="attackers"/> beats alone.</summary>
    internal Fight BestBlock(IEnumerable<Permanent> attackers, IEnumerable<Permanent> blockers, AttackChange change = default)
    {
        var mine = Attackers(attackers);
        if (mine.Count == 0) return default;
        foreach (var blocker in blockers.Where(blocker => Opposes(blocker) && !blocker.IsTapped)
                     .OrderByDescending(SacrificeTradePolicy.Value))
            foreach (var attacker in mine)
            {
                if (!MayWin(attacker, blocker, change)) continue;
                if (_left == 0) return default;
                if (Play(attacker, blocker.Controller!, [blocker], change) is > 0 and var worth) return new(attacker, blocker, worth);
            }
        return default;
    }

    /// <summary>The attacker that gains most when everything able to block it does so.</summary>
    internal Fight BestLure(IEnumerable<Permanent> attackers, ObjectFilter? eligible, Permanent? source, AttackChange change = default)
    {
        var best = default(Fight);
        foreach (var attacker in Attackers(attackers).OrderByDescending(creature => BodyOf(creature).Toughness))
            foreach (var defender in _game.AllPlayers)
            {
                if (_left == 0) return best;
                if (!ContextOpponents.AreOpposed(_game.Self, defender)
                    || !Blockers(defender).Any(blocker => MayWin(attacker, blocker, change))) continue;
                var forced = Blockers(defender).Where(blocker => BlockLegality.CanBlock(blocker, attacker, _effects)
                    && !_costs.IsTaxed(blocker, attacker)
                    && (eligible is null || LiveDefinition.Matches(eligible, new LiveScope(source, _game.Self, _effects), blocker))).ToArray();
                if (forced.Length == 0 || !forced.Any(blocker => MayWin(attacker, blocker, change))) continue;
                var worth = Play(attacker, defender, forced, change);
                if (worth > best.Worth) best = new(attacker, null, worth);
            }
        return best;
    }

    private List<Permanent> Attackers(IEnumerable<Permanent> creatures)
    {
        if (_able.Count == 0) return [];
        var able = new HashSet<Permanent>(_able, ReferenceEqualityComparer.Instance);
        return [.. creatures.Where(able.Contains)];
    }

    private IReadOnlyList<Permanent> Blockers(Player defender) =>
        _blockers.TryGetValue(defender, out var known) ? known
            : _blockers[defender] = CombatDeclarationRules.EligibleBlockers(defender, _effects);

    private bool Opposes(Permanent creature) =>
        creature.Controller is { } controller && ContextOpponents.AreOpposed(_game.Self, controller);

    // What the attacker gains when these creatures have to block it, 0 when it is the one that is lost.
    private int Play(Permanent attacker, Player defender, IReadOnlyList<Permanent> forced, AttackChange change)
    {
        _left--;
        if (!Reaches(attacker, defender)) return 0;
        var request = new BlockRequest(defender, [attacker], forced, _effects, _costs);
        var plan = new BlockPlan([.. forced.Select(blocker => new BlockerDeclaration(blocker, attacker))]);
        if (request.RequirementsToObey >= forced.Count || request.CostOf(plan) is not null || request.Check(plan) is not null) return 0;
        var lost = CombatExchangeForecast.Play(defender, [attacker], plan, attackChange: change).Departures;
        if (lost.Contains(attacker) && !LeavesThisTurn(attacker)) return 0;
        return lost.Where(forced.Contains).Sum(SacrificeTradePolicy.Value);
    }

    // CR 508.1c-d: a free attack on this player that the whole declaration allows.
    private bool Reaches(Permanent attacker, Player defender)
    {
        if (_declaration is null) return _game.Combat?.AttackOf(attacker)?.Target.DefendingPlayer == defender.Id;
        var plan = _declaration.Repair(new CombatPlan([new(attacker, defender)]));
        return _declaration.CostOf(plan) is null && plan.Attackers.Any(attack =>
            attack.Attacker == attacker && attack.DefendingPlayerOrPlaneswalker == defender);
    }

    // A cheap first look, so that the forecasts go to fights that can be won.
    private bool MayWin(Permanent attacker, Permanent blocker, AttackChange change)
    {
        var (damage, _, deathtouch) = BodyOf(attacker);
        damage += change.Power;
        return damage > 0 && (deathtouch || damage >= BodyOf(blocker).Toughness);
    }

    private Body BodyOf(Permanent creature) => _bodies.TryGetValue(creature, out var body) ? body
        : _bodies[creature] = new(creature.CombatDamagePower() * (CombatAbilities.HasDoubleStrike(creature) ? 2 : 1),
            creature.GetEffectiveToughness() - creature.MarkedDamage, CombatAbilities.HasDeathtouch(creature));

    // An attacker that is gone at the end step anyway loses nothing in its fight.
    private static bool LeavesThisTurn(Permanent creature) => BriefTokenPolicy.LeavesThisTurn(creature)
        || creature.Abilities.Any(static ability => ability is Abilities.TriggeredAbility { Definition:
            { Optional: false, If: null, When: TriggerDef.EachPlayerStep { Step: StepStateType.End }, Effect: EffectDef.SacrificeSource } });
}
