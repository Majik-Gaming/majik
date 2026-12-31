using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

/// <summary>Compares full and lone attacks using the public declaration (CR 506.5, 508.3).</summary>
internal sealed class DeclaredGroupValue : CombatForecastRule
{
    internal static DeclaredGroupValue Instance { get; } = new();

    internal override bool ValuesDeclaration => true;

    internal override void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally) { }

    internal override void AddDeclaration(TriggeredAbility trigger, Player actor, IReadOnlyList<AttackerDeclaration> attacks,
        Dictionary<object, int> targets, ref CombatForecastTally tally, ref Dictionary<Permanent, AttackChange>? changes)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source
            || trigger.Definition is not { } ability) return;
        if (ability.When is TriggerDef.AttacksAlone alone)
        {
            if (attacks.Count != 1) return;
            var (attacker, target) = attacks[0];
            var matches = new WatchedSubjectMatches();
            if (alone.DirectPlayer && target is not Player
                || !alone.Subject.Matches(attacker, target, source, controller, ref matches)) return;
            if (TurnChangeRows.Of(ability.Effect) is { Who: Affected.TriggeringPermanent } change)
                AddChange(attacker, ChangeOf(change, ability.Effect, source, controller, attacker), ref changes);
            else if (ability.Effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent } put
                && put.Counter == CounterType.PlusOnePlusOne)
            {
                AddChange(attacker, new(put.Count, put.Count), ref changes);
                tally.InstructionValue += CreatureSacrificeActivationPolicy.CounterBonus * put.Count;
            }
            WatchedAttackValue.Weigh(ability.Effect, new(actor, controller, attacker.Controller,
                CreatureAttacksEvent.DefendingPlayerOf(target), null, attacker), source, attacker, target, ref tally);
            return;
        }

        if (ability.When is not TriggerDef.DeclaredGroup group) return;
        var cohort = TurnChangeRows.Of(ability.Effect) is { Who: Affected.DeclaredAttackers, Amount: null } together
            ? together : null;
        if (group.Form == TriggerDef.DeclaredGroupForm.EquippedCreatureAndOthers)
        {
            if (attacks.Count <= group.AtLeast || !attacks.Any(attack => attack.Attacker == source.AttachedTo)) return;
            if (cohort is not null)
                foreach (var attack in attacks)
                    AddChange(attack.Attacker, ChangeOf(cohort, ability.Effect, source, controller, null), ref changes);
            WatchedAttackValue.Weigh(ability.Effect, new(actor, controller, actor, null, null), source,
                attacks[0].Attacker, attacks[0].DefendingPlayerOrPlaneswalker, ref tally);
            return;
        }

        foreach (var (target, count) in targets)
        {
            if (count < group.AtLeast || !group.MatchesSide(actor, target, controller)) continue;
            WatchedSubject? subject = group.With is { } filter ? new(filter, TriggerPlayer.You, false, null) : null;
            var qualifying = attacks.Where(attack => ReferenceEquals(attack.DefendingPlayerOrPlaneswalker, target)
                && (subject is not { } watched || watched.Matches(attack.Attacker, source, controller, atDeclaration: true)))
                .ToArray();
            if (qualifying.Length < group.AtLeast) continue;
            if (cohort is not null)
                foreach (var attack in qualifying)
                    AddChange(attack.Attacker, ChangeOf(cohort, ability.Effect, source, controller, null), ref changes);
            var defender = CreatureAttacksEvent.DefendingPlayerOf(target);
            var named = group.Form == TriggerDef.DeclaredGroupForm.OpponentAttacksYourPlaneswalker ? actor : defender;
            var worth = new AttackInstructionWorth(actor, controller, actor, defender, named);
            if (ability.Effect is EffectDef.GainLife gain
                && gain.Amount.AsCounted is { Expression: var amount, Each: var each }
                && amount == CountNoun.CurrentAttackers && worth.Recipient(gain.Who) is { } recipient)
                tally.InstructionValue += LifeGainRiderPolicy.Worth(actor, recipient, attacks.Count * (each ?? 1));
            else
                WatchedAttackValue.Weigh(ability.Effect, worth, source, qualifying[0].Attacker, target, ref tally);
        }
    }

    private static AttackChange ChangeOf(TurnChange change, EffectDef effect, Permanent source, Player controller, Permanent? attacker)
    {
        var amount = effect is EffectDef.WhereX counted
            ? counted.BattlefieldAmount(new LiveScope(source, controller, source.ActiveEffects), attacker) ?? 0 : 1;
        return new(change.Power * amount, change.Toughness * amount, change.Keywords.Contains("Double strike"),
            change.Keywords.Contains("First strike"), change.Keywords.Contains("Lifelink"),
            change.Keywords.Contains("Indestructible"), change.Keywords.Contains("Menace"));
    }

    private static void AddChange(Permanent attacker, AttackChange change, ref Dictionary<Permanent, AttackChange>? changes)
    {
        if (change == default) return;
        changes ??= [];
        changes[attacker] = changes.GetValueOrDefault(attacker) + change;
    }

    internal static CombatPlan Improve(GameContext context, AttackRequest request, CombatPlan plan)
    {
        var actor = context.Self;
        if (actor.Game?.Services.Triggers.HasDeclarationForecast != true) return plan;
        if (WatchedCombatForecast.For(actor) is not { ValuesDeclaration: true } forecast) return plan;
        plan = KeepAlive(request, plan, forecast, actor);
        if (plan.Attackers.Any(attack => attack.DefendingPlayerOrPlaneswalker is not Player)) return plan;
        return CompareDeclarations(context, request, plan, forecast);
    }

    /// <summary>Leaves out the attack on a player or planeswalker whose watcher would take the bot's last life: it resolves
    /// before combat damage, so nothing that attack wins comes in time (CR 508.2, 704.5a).</summary>
    private static CombatPlan KeepAlive(AttackRequest request, CombatPlan plan, WatchedCombatForecast forecast, Player actor)
    {
        if (!LifePayment.IsLethal(actor, forecast.Declaration(plan.Attackers, out _).LifeCost)) return plan;
        var lost = 0;
        var kept = new List<AttackerDeclaration>();
        foreach (var group in plan.Attackers.GroupBy(attack => attack.DefendingPlayerOrPlaneswalker, ReferenceEqualityComparer.Instance))
        {
            var cost = forecast.Declaration([.. group], out _).LifeCost;
            if (cost > 0 && LifePayment.IsLethal(actor, lost + cost)) continue;
            lost += cost;
            kept.AddRange(group);
        }
        return request.Repair(new CombatPlan(kept));
    }

    private static CombatPlan CompareDeclarations(GameContext context, AttackRequest request, CombatPlan plan,
        WatchedCombatForecast forecast)
    {
        var actor = context.Self;
        var blocks = new Dictionary<Player, DeclaredAttackBlocks>();
        var opponents = context.Opponents.Count;
        var best = plan;
        var baseReward = forecast.Declaration(plan.Attackers, out var baseChanges);
        var baseWatched = baseReward != default || baseChanges is not null;
        var (bestScore, baseDefeats) = Score(plan, baseReward, baseChanges);
        if (baseDefeats > 0) return plan;
        var empty = new CombatPlan([]);
        if (bestScore < 0 && baseWatched && request.Check(empty) is null)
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
            if (defender is Player player && Consider(new CombatPlan([new(attacker, player)]))) return best;
        }
        return best;

        bool Consider(CombatPlan candidate)
        {
            if (request.CostOf(candidate) is not null || request.Check(candidate) is not null
                || forecast.KeepSafe(candidate).Attackers.Count != candidate.Attackers.Count) return false;
            var reward = forecast.Declaration(candidate.Attackers, out var changes);
            if (LifePayment.IsLethal(actor, reward.LifeCost) || !baseWatched && reward == default && changes is null) return false;
            var (score, defeats) = Score(candidate, reward, changes);
            var winsNow = opponents > 0 && defeats == opponents;
            if (!winsNow && (score <= bestScore || candidate.Attackers.Any(TapsAnotherCreature)
                && (opponentCanWin ??= context.Opponents.Any(other => OpponentThreat.CanWinSoon(actor, other))))) return false;
            if (candidate.Attackers.Count > 1 && GroupRemovalPolicy.KeepHome(context, candidate).Attackers.Count != candidate.Attackers.Count)
                return false;
            if (!winsNow && DamageEventCombatRisk.CanMatter(actor))
            {
                var sent = new List<Permanent>();
                foreach (var attack in candidate.Attackers)
                {
                    if (DamageEventCombatRisk.KeepsAttackerHome(actor, attack.Attacker, sent,
                        blocks[(Player)attack.DefendingPlayerOrPlaneswalker].Blockers)) return false;
                    sent.Add(attack.Attacker);
                }
            }
            best = candidate;
            bestScore = score;
            return winsNow;
        }

        // A creature that the first plan sends too is no blocker lost.
        bool TapsAnotherCreature(AttackerDeclaration attack) => !CombatAbilities.HasVigilance(attack.Attacker)
            && plan.Attackers.All(first => first.Attacker != attack.Attacker);

        (int Score, int Defeats) Score(CombatPlan choice, CombatForecastTally reward, Dictionary<Permanent, AttackChange>? changes)
        {
            var score = reward.InstructionValue + reward.DefenderPressure - reward.LifeCost;
            var defeated = 0;
            foreach (var group in choice.Attackers.GroupBy(attack => (Player)attack.DefendingPlayerOrPlaneswalker))
            {
                var player = group.Key;
                if (!blocks.TryGetValue(player, out var board)) blocks.Add(player, board = new(player));
                var (worth, defeats) = board.Estimate(group, changes);
                score += worth;
                if (defeats && ContextOpponents.AreOpposed(actor, player)) defeated++;
            }
            return (score, defeated);
        }
    }
}
