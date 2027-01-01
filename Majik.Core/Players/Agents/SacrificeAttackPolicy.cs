using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Forecast the combat damage bought by a sacrifice that resolves before blockers (CR 508.2, 509.1).
/// Attack declarations and the later payment decision use the same public-board estimate.</summary>
public static class SacrificeAttackPolicy
{
    internal readonly record struct Change(Affected Who, int Power = 0, bool DoubleStrike = false,
        bool Trample = false, bool Unblockable = false);

    internal static Change? ChangeOf(EffectDef effect)
    {
        if (effect is EffectDef.RestrictCombat { Restrictions: [CombatRestriction.CannotBeBlocked] } restriction)
            return new(restriction.Who, Unblockable: true);
        if (TurnChangeRows.Of(effect) is not { } turn) return null;
        var doubles = turn.Keywords.Contains("Double strike");
        var tramples = turn.Keywords.Contains("Trample");
        return turn.Power > 0 || doubles || tramples ? new(turn.Who, turn.Power, doubles, tramples) : null;
    }

    internal static int? ValueBeforeBlocks(EffectDef effect, EffectContext context, Permanent fodder)
    {
        var you = context.Controller;
        if (you.Game is not { } game) return null;
        var combat = game.Combat is { BlockersDeclared: false, CombatDamageDealt: false } pending ? pending : null;
        var ownAttack = combat is not null ? combat.AttackingPlayer == you
            : game.CurrentStep == StepStateType.BeginningOfCombat && game.Services.Effects.ActivePlayer == you;
        if (!ownAttack || ChangeOf(effect) is not { } change) return null;
        var recipients = change.Who.Resolve(context).OfType<Permanent>().ToHashSet();
        if (recipients.Count == 0) return 0;

        if (combat is not null)
        {
            var attackers = combat.AttackingCreatures();
            return combat.DefendingPlayers.Sum(defender =>
                AddedDamage(defender, attackers.Where(a => ReferenceEquals(combat.DefenderOf(a), defender)).ToArray(),
                    fodder, change, recipients.Contains));
        }

        // A beginning-of-combat trigger resolves before there is a declaration (CR 507.1).
        var effects = game.Services.Effects;
        var eligible = CombatDeclarationRules.EligibleAttackers(you, game.Players, effects);
        var request = new AttackRequest(you, eligible, game.Players, effects, game.Services.AttackRestrictions);
        return request.Defenders.OfType<Player>().Select(defender =>
        {
            var attackers = eligible.Where(a => a != fodder && request.DefendersFor(a).Contains(defender)).ToArray();
            var proposal = new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, defender)).ToArray());
            return request.CostOf(proposal) is null && request.Check(proposal) is null
                ? AddedDamage(defender, attackers, fodder, change, recipients.Contains) : 0;
        }).DefaultIfEmpty(0).Max();
    }

    private static int AddedDamage(Player defender, IReadOnlyList<Permanent> attackers, Permanent fodder,
        Change change, Func<Permanent, bool> includes, AttackerPumpForecast? pending = null)
    {
        var before = Harm(defender, attackers, pending: pending);
        var after = Harm(defender, attackers, fodder, change, includes, pending);
        if (before.Kills(defender)) return after.Kills(defender) ? 0 : -SacrificeGain.Win;
        // At a table the kill is worth its damage alone while another opponent can answer it with one (CR 802.1).
        if (after.Kills(defender) && fodder.Controller is { Game: { } game } you
            && SacrificeGain.EndsWell(defender, [.. game.Players.Where(p => p != you && !p.HasLost)], you)) return SacrificeGain.Win;
        // The payment policy already charges for losing an attacker's own contribution.
        var withoutFodder = attackers.Contains(fodder) ? Harm(defender, attackers, fodder, pending: pending) : before;
        return Math.Max(0, after.Life - withoutFodder.Life + after.Poison - withoutFodder.Poison);
    }

    // The defender stops what it can: each hit, the hardest first, by the creatures that can stop the fewest of them, so a
    // flyer's only blocker is not spent on the ground. Only the blockers still free then soak up trample damage: one that
    // could stop another attacker is worth more there. Menace needs several blockers (CR 702.19b, 702.111b).
    // Pending is what the attack triggers still to come add; none once attackers are declared.
    private static OpponentThreat.Harm Harm(Player defender, IReadOnlyList<Permanent> attackers, Permanent? fodder = null,
        Change change = default, Func<Permanent, bool>? includes = null, AttackerPumpForecast? pending = null,
        bool unblocked = false)
    {
        var sent = attackers.Where(a => a != fodder).ToArray();
        var boosted = pending?.Project(sent);
        var threats = sent.Select(a =>
        {
            var bonus = includes?.Invoke(a) == true ? change : default;
            var power = Math.Max(0, (boosted is null ? a.CombatDamagePower() : boosted[a].Damage) + bonus.Power);
            var strikes = bonus.DoubleStrike || CombatAbilities.HasDoubleStrike(a) ? 2 : 1;
            return (Attacker: a, Damage: power * strikes, Bonus: bonus, Strikes: strikes);
        }).Where(threat => threat.Damage > 0).OrderByDescending(threat => threat.Damage).ToArray();
        var spare = unblocked ? [] : defender.Zones.Battlefield.CardsView.Creatures().Where(b => !b.IsTapped)
            .OrderBy(b => threats.Count(threat => !threat.Bonus.Unblockable && BlockLegality.CanBlock(b, threat.Attacker, null)))
            .ThenByDescending(Endures).ToList();

        var blocks = new (int Blockers, int Soaked)[threats.Length];
        for (var i = 0; i < threats.Length && spare.Count > 0; i++)
        {
            if (threats[i].Bonus.Unblockable) continue;
            var needed = CombatDeclarationRules.MinBlockers(threats[i].Attacker);
            if (needed <= (CombatDeclarationRules.MaxBlockers(threats[i].Attacker) ?? needed)) Block(i, needed);
        }
        for (var i = 0; i < threats.Length && spare.Count > 0; i++)
        {
            if (blocks[i].Blockers == 0 || !Tramples(i)) continue;
            var most = CombatDeclarationRules.MaxBlockers(threats[i].Attacker) ?? int.MaxValue;
            while (blocks[i].Soaked < threats[i].Damage && blocks[i].Blockers < most && Block(i, 1)) { }
        }

        var harm = new OpponentThreat.Harm();
        for (var i = 0; i < threats.Length; i++)
        {
            if (blocks[i].Blockers > 0 && !Tramples(i)) continue;
            var (attacker, dealt) = (threats[i].Attacker, threats[i].Damage - blocks[i].Soaked);
            var strikes = blocks[i].Blockers == 0 ? threats[i].Strikes : 1;
            var arriving = strikes * StandingDamageForecast.Arriving(defender.Replacements, defender, dealt / strikes, attacker, combat: true);
            if (arriving > 0) harm += OpponentThreat.HarmOf(attacker, arriving);
        }
        return harm;

        static int Endures(Permanent blocker) => Math.Max(0, blocker.GetEffectiveToughness() - blocker.MarkedDamage);
        bool Tramples(int i) => threats[i].Bonus.Trample || CombatAbilities.HasTrample(threats[i].Attacker);
        bool Block(int i, int count)
        {
            var attacker = threats[i].Attacker;
            var chosen = spare.Where(b => BlockLegality.CanBlock(b, attacker, null)).Take(count).ToArray();
            if (chosen.Length < count) return false;
            foreach (var blocker in chosen)
            {
                spare.Remove(blocker);
                blocks[i].Soaked += CombatAbilities.HasDeathtouch(attacker) ? 1 : Endures(blocker);
            }
            blocks[i].Blockers += count;
            return true;
        }
    }

    /// <summary>Consider a free, legal attack whose paid trigger adds a lethal hit. Ordinary attacks
    /// still go through the caller's attack policy and the engine's declaration judge.</summary>
    public static CombatPlan Improve(GameContext context, CombatPlan plan)
    {
        if (context.AttackDeclaration is not { Unpaid: false, Eligible.Count: > 0 } request
            || context.Self.Game is not { } game) return plan;
        var candidates = game.Services.Triggers.CombatForecastTriggers;
        for (var i = 0; i < candidates.Count; i++)
        {
            var trigger = candidates[i];
            if (trigger.Definition is not { If: null, When: var when,
                    Effect: EffectDef.MayPay { Price: CostDef.Sacrifice { Count: 1 }, Then: not null } paid }
                || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !ReferenceEquals(source.Controller, context.Self)) continue;

            var selfAttack = when is TriggerDef.AttacksSelf { While: null };
            if (!selfAttack && when is not TriggerDef.PlayerAttacks
                { While: null, With: null, ByAnyPlayer: false, ByOpponent: false, AgainstEnchantedPlayer: false }) continue;

            if (trigger.IsActiveFace() && source.EffectiveAbilities.Contains(trigger)
                && WinningAttack(request, source, paid, selfAttack) is { } wins) return wins;
        }
        return plan;
    }

    // Candidate construction stays off the path for a battlefield with no matching trigger.
    private static CombatPlan? WinningAttack(AttackRequest request, Permanent source, EffectDef.MayPay paid, bool selfAttack)
    {
        var you = request.Attacker;
        var (effect, draws) = paid.Then is EffectDef.Sequence
            { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed cards }, var next] }
            ? (next, cards.Value) : (paid.Then!, 0);
        if (draws > you.Zones.Library.Count && Fx.MayChooseToDraw(you, 1)
            || ChangeOf(effect) is not { } change
            || change.Who is not (Affected.ThisObject or Affected.Each)) return null;
        var cost = (SacrificeFilteredCost)paid.Price.Bind(new CostContext(source, you) { Resolving = true });
        if (cost.EligiblePermanents(you).FirstOrDefault() is not { } fodder) return null;

        var scope = new LiveScope(source, you, request.Effects);
        bool Helps(Permanent attacker) => change.Who is Affected.Each { ManaValue: null } group
            ? LiveDefinition.Picks(group.Filter, scope, attacker)
            : change.Who is Affected.ThisObject && attacker == source;
        var defenders = request.Defenders;
        var pending = AttackerPumpForecast.For(you);
        foreach (var defender in defenders.OfType<Player>())
        {
            var eligible = request.Eligible.Where(a => a != fodder && request.DefendersFor(a, defenders).Contains(defender)).ToArray();
            if (selfAttack && !eligible.Contains(source)) continue;
            // Try the trigger's own attacker first so a lethal evasive attacker can go alone.
            if (selfAttack && Wins(defender, [source]) is { } solo) return solo;
            if (eligible.Length > 0 && Wins(defender, eligible) is { } groupAttack) return groupAttack;
        }

        return null;

        CombatPlan? Wins(Player defender, Permanent[] attackers)
        {
            // Most attacks can't kill even unblocked, and then no blocks are weighed.
            if (!Harm(defender, attackers, fodder, change, Helps, pending, unblocked: true).Kills(defender)
                || AddedDamage(defender, attackers, fodder, change, Helps, pending) != SacrificeGain.Win) return null;
            var proposal = new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, defender)).ToArray());
            return request.CostOf(proposal) is null && request.Check(proposal) is null ? proposal : null;
        }
    }
}
