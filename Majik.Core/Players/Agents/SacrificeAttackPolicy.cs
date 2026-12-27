using Majik.Core.Abilities;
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
        Change change, Func<Permanent, bool> includes)
    {
        var before = Harm(defender, attackers);
        var after = Harm(defender, attackers, fodder, change, includes);
        if (before.Kills(defender)) return after.Kills(defender) ? 0 : -SacrificeGain.Win;
        if (after.Kills(defender)) return SacrificeGain.Win;
        // The payment policy already charges for losing an attacker's own contribution.
        var withoutFodder = attackers.Contains(fodder) ? Harm(defender, attackers, fodder) : before;
        return Math.Max(0, after.Life - withoutFodder.Life + after.Poison - withoutFodder.Poison);
    }

    // Use each blocker once in a greedy assignment. Spend the best legal blockers on the hardest hits first.
    // Menace needs multiple legal blockers and trample can absorb several (CR 702.111b, 702.19b).
    private static OpponentThreat.Harm Harm(Player defender, IReadOnlyList<Permanent> attackers, Permanent? fodder = null,
        Change change = default, Func<Permanent, bool>? includes = null)
    {
        var spare = defender.Zones.Battlefield.CardsView.Creatures().Where(b => !b.IsTapped)
            .OrderByDescending(b => b.GetEffectiveToughness() - b.MarkedDamage).ToList();
        var threats = attackers.Where(a => a != fodder).Select(a =>
        {
            var bonus = includes?.Invoke(a) == true ? change : default;
            var power = Math.Max(0, a.CombatDamagePower() + bonus.Power);
            var strikes = bonus.DoubleStrike || CombatAbilities.HasDoubleStrike(a) ? 2 : 1;
            return (Attacker: a, Damage: power * strikes, Bonus: bonus);
        }).OrderByDescending(a => a.Damage);

        var harm = new OpponentThreat.Harm();
        foreach (var (attacker, damage, bonus) in threats)
        {
            if (damage == 0) continue;
            var dealt = damage;
            if (!bonus.Unblockable)
            {
                var tramples = bonus.Trample || CombatAbilities.HasTrample(attacker);
                var minimum = CombatDeclarationRules.MinBlockers(attacker);
                var maximum = CombatDeclarationRules.MaxBlockers(attacker) ?? spare.Count;
                var legal = spare.Where(b => BlockLegality.CanBlock(b, attacker, null)).Take(maximum).ToArray();
                if (legal.Length >= minimum)
                {
                    for (var i = 0; i < legal.Length; i++)
                    {
                        var blocker = legal[i];
                        spare.Remove(blocker);
                        dealt -= CombatAbilities.HasDeathtouch(attacker)
                            ? 1 : Math.Max(0, blocker.GetEffectiveToughness() - blocker.MarkedDamage);
                        if (i + 1 >= minimum && (!tramples || dealt <= 0)) break;
                    }
                    if (!tramples) continue;
                }
            }
            if (dealt > 0 && defender.Replacements?.Lessens(
                    new DamageIntent(attacker, dealt, TargetPlayer: defender) { IsCombatDamage = true }) != true)
                harm += OpponentThreat.HarmOf(attacker, dealt);
        }
        return harm;
    }

    /// <summary>Consider a free, legal attack whose paid trigger adds a lethal hit. Ordinary attacks
    /// still go through the caller's attack policy and the engine's declaration judge.</summary>
    public static CombatPlan Improve(GameContext context, CombatPlan plan)
    {
        if (context.AttackDeclaration is not { Unpaid: false, Eligible.Count: > 0 } request) return plan;
        var you = context.Self;
        var battlefield = you.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            if (battlefield[i] is not Permanent permanent) continue;
            var abilities = permanent.EffectiveAbilities;
            for (var j = 0; j < abilities.Count; j++)
            {
                if (abilities[j] is not TriggeredAbility
                    {
                        Definition: { If: null, Optional: false, Targets.Count: 0, When: var when,
                            Effect: EffectDef.MayPay { Price: CostDef.Sacrifice { Count: 1 } } paid },
                    }) continue;
                var selfAttack = when is TriggerDef.AttacksSelf { While: null };
                if (!selfAttack && when is not TriggerDef.PlayerAttacks
                    { With: null, ByAnyPlayer: false, ByOpponent: false, AgainstEnchantedPlayer: false }) continue;

                if (WinningAttack(request, permanent, paid, selfAttack) is { } wins) return wins;
            }
        }
        return plan;
    }

    // Candidate construction stays off the path for a battlefield with no matching trigger.
    private static CombatPlan? WinningAttack(AttackRequest request, Permanent source, EffectDef.MayPay paid, bool selfAttack)
    {
        var you = request.Attacker;
        var (effect, draws) = paid.Then is EffectDef.Sequence
            { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed cards }, var next] }
            ? (next, cards.Value) : (paid.Then, 0);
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
            if (AddedDamage(defender, attackers, fodder, change, Helps) != SacrificeGain.Win) return null;
            var proposal = new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, defender)).ToArray());
            return request.CostOf(proposal) is null && request.Check(proposal) is null ? proposal : null;
        }
    }
}
