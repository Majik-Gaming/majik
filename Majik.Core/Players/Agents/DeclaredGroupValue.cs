using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Compares full and lone attacks using the public declaration (CR 506.5, 508.3).</summary>
internal sealed class DeclaredGroupValue : CombatForecastRule
{
    internal static DeclaredGroupValue Instance { get; } = new();

    internal override bool ValuesDeclaration => true;

    internal override void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally) { }

    internal override int DeclarationValue(TriggeredAbility trigger, Player actor,
        IReadOnlyList<AttackerDeclaration> attacks, Dictionary<object, int> targets,
        ref Dictionary<Permanent, int>? damageChanges)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source
            || trigger.Definition is not { } ability) return 0;
        var counted = ability.Effect as EffectDef.WhereX;
        var pump = CountedTurnChangeFamily.Pump(counted?.Then ?? ability.Effect);
        if (ability.When is TriggerDef.AttacksAlone alone)
        {
            if (attacks.Count != 1) return 0;
            var (attacker, target) = attacks[0];
            var matches = new WatchedSubjectMatches();
            if (alone.DirectPlayer && target is not Player
                || !alone.Subject.Matches(attacker, target, source, controller, ref matches)) return 0;
            var worth = new AttackInstructionWorth(actor, controller, attacker.Controller,
                CreatureAttacksEvent.DefendingPlayerOf(target), null);
            if (pump is not null)
            {
                var amount = counted?.BattlefieldAmount(new LiveScope(source, controller, source.ActiveEffects), attacker) ?? 0;
                AddChange(attacker, pump, amount, ref damageChanges);
            }
            return ability.Effect.AttackInstructionValue(worth);
        }

        if (ability.When is not TriggerDef.DeclaredGroup group) return 0;
        var cohortPump = pump is { Who: Affected.DeclaredAttackers } && counted is null ? pump : null;
        if (group.Form == TriggerDef.DeclaredGroupForm.EquippedCreatureAndOthers)
        {
            if (attacks.Count <= group.AtLeast || !attacks.Any(attack => attack.Attacker == source.AttachedTo)) return 0;
            if (cohortPump is not null)
                foreach (var attack in attacks) AddChange(attack.Attacker, cohortPump, 0, ref damageChanges);
            return ability.Effect.AttackInstructionValue(new(actor, controller, actor, null, null));
        }

        var value = 0;
        foreach (var (target, count) in targets)
        {
            if (count < group.AtLeast || !group.MatchesSide(actor, target, controller)) continue;
            if (group.With is not null || cohortPump is not null)
            {
                WatchedSubject? subject = group.With is { } filter ? new(filter, TriggerPlayer.You, false, null) : null;
                var qualifying = attacks.Where(attack => ReferenceEquals(attack.DefendingPlayerOrPlaneswalker, target)
                    && (subject is not { } watched || watched.Matches(attack.Attacker, source, controller, atDeclaration: true)))
                    .ToArray();
                if (qualifying.Length < group.AtLeast) continue;
                if (cohortPump is not null)
                    foreach (var attack in qualifying) AddChange(attack.Attacker, cohortPump, 0, ref damageChanges);
            }
            var defender = CreatureAttacksEvent.DefendingPlayerOf(target);
            var named = group.Form == TriggerDef.DeclaredGroupForm.OpponentAttacksYourPlaneswalker ? actor : defender;
            var worth = new AttackInstructionWorth(actor, controller, actor, defender, named);
            value += ability.Effect is EffectDef.GainLife gain
                && gain.Amount.AsCounted is { Expression: var amount, Each: var each }
                && amount == CountNoun.CurrentAttackers && worth.Recipient(gain.Who) is { } recipient
                ? LifeGainRiderPolicy.Worth(actor, recipient, attacks.Count * (each ?? 1))
                : ability.Effect.AttackInstructionValue(worth);
        }
        return value;
    }

    private static void AddChange(Permanent attacker, EffectDef.ModifyPt pump, int amount,
        ref Dictionary<Permanent, int>? changes)
    {
        var axis = attacker.ActiveEffects?.AssignsByToughness(attacker) == true ? pump.Toughness : pump.Power;
        var change = axis.Printed ?? (axis.XMultiplier ?? 0) * amount;
        if (change == 0) return;
        changes ??= [];
        changes[attacker] = changes.GetValueOrDefault(attacker) + change;
    }

    internal static CombatPlan Improve(GameContext context, AttackRequest request, CombatPlan plan)
    {
        var actor = context.Self;
        if (actor.Game?.Services.Triggers.HasDeclarationForecast != true) return plan;
        if (WatchedCombatForecast.For(actor) is not { ValuesDeclaration: true } forecast) return plan;
        if (plan.Attackers.Any(attack => attack.DefendingPlayerOrPlaneswalker is not Player)) return plan;
        var blockers = new Dictionary<Player, IReadOnlyList<Permanent>>();
        var opponents = context.Opponents.Count;
        var best = plan;
        var baseReward = forecast.DeclarationValue(plan.Attackers, out var baseChanges);
        var (bestScore, baseDefeats) = Score(plan, baseReward, baseChanges);
        if (baseDefeats > 0) return plan;
        var empty = new CombatPlan([]);
        if (bestScore < 0 && request.Check(empty) is null)
        {
            best = empty;
            bestScore = 0;
        }
        var defenders = request.Defenders;
        bool? opponentCanWin = null;
        var narrower = Math.Max(1, plan.Attackers.Count);
        if (request.Eligible.Count > narrower)
        {
            foreach (var defender in defenders.OfType<Player>())
            {
                var broad = request.Eligible.Where(attacker => request.DefendersFor(attacker, defenders).Contains(defender))
                    .Select(attacker => new AttackerDeclaration(attacker, defender)).ToArray();
                if (broad.Length > narrower && Consider(new CombatPlan(broad))) return best;
            }
        }
        foreach (var attacker in request.Eligible)
        foreach (var defender in request.DefendersFor(attacker, defenders))
        {
            if (defender is not Player player || !AttackRewardPolicy.CanHitPlayerUnblocked(attacker, player)) continue;
            if (Consider(new CombatPlan([new(attacker, player)]))) return best;
        }
        return best;

        bool Consider(CombatPlan candidate)
        {
            if (request.CostOf(candidate) is not null || request.Check(candidate) is not null
                || forecast.KeepSafe(candidate).Attackers.Count != candidate.Attackers.Count) return false;
            var reward = forecast.DeclarationValue(candidate.Attackers, out var changes);
            if (reward == 0 && changes is null && baseReward == 0 && baseChanges is null) return false;
            var (score, defeats) = Score(candidate, reward, changes);
            var winsNow = opponents > 0 && defeats == opponents;
            if (!winsNow && (score <= bestScore || candidate.Attackers.Any(attack => !CombatAbilities.HasVigilance(attack.Attacker))
                && (opponentCanWin ??= context.Opponents.Any(other => OpponentThreat.CanWinSoon(actor, other))))) return false;
            if (candidate.Attackers.Count > 1 && GroupRemovalPolicy.KeepHome(context, candidate).Attackers.Count != candidate.Attackers.Count)
                return false;
            if (!winsNow && DamageEventCombatRisk.CanMatter(actor))
            {
                var sent = new List<Permanent>();
                foreach (var attack in candidate.Attackers)
                {
                    if (DamageEventCombatRisk.KeepsAttackerHome(actor, attack.Attacker, sent,
                        blockers[(Player)attack.DefendingPlayerOrPlaneswalker])) return false;
                    sent.Add(attack.Attacker);
                }
            }
            best = candidate;
            bestScore = score;
            return winsNow;
        }

        (int Score, int Defeats) Score(CombatPlan choice, int score, Dictionary<Permanent, int>? changes)
        {
            var defeated = 0;
            foreach (var group in choice.Attackers.GroupBy(attack => (Player)attack.DefendingPlayerOrPlaneswalker))
            {
                var player = group.Key;
                if (!blockers.TryGetValue(player, out var ready))
                {
                    ready = BattlefieldGroupGatherer.ControlledBy(player).OfType<Permanent>()
                        .Where(blocker => !blocker.IsTapped && blocker.IsEffectivelyCreature() && !CombatAbilities.HasCantBlock(blocker))
                        .ToArray();
                    blockers.Add(player, ready);
                }
                var dealt = DamageEventCombatRisk.OpenDamage(group.Select(attack => attack.Attacker), ready, attacker =>
                {
                    if (changes is null || !changes.TryGetValue(attacker, out var change)) return OpponentThreat.AttackDamage(attacker);
                    var assigned = attacker.ActiveEffects?.AssignsByToughness(attacker) == true
                        ? attacker.GetEffectiveToughness() : attacker.GetEffectivePower();
                    var damage = Math.Max(0, assigned + change);
                    return CombatAbilities.HasDoubleStrike(attacker) ? damage * 2 : damage;
                });
                score += dealt;
                if (dealt >= player.LifeTotal && ContextOpponents.AreOpposed(actor, player)) defeated++;
            }
            return (score, defeated);
        }
    }
}
