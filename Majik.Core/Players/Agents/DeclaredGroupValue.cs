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
using Majik.Core.Layers;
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
        IReadOnlyDictionary<object, List<AttackerDeclaration>>? targets, ref CombatForecastTally tally,
        ref Dictionary<Permanent, AttackChange>? changes)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source
            || trigger.Definition is not { } ability) return;
        if (ability.When is TriggerDef.AttacksAlone alone)
        {
            if (alone.DirectPlayer && targets is not null)
            {
                foreach (var (target, partition) in targets)
                    if (alone.Counts(target, attacks.Count, partition.Count))
                        AddLone(alone, partition[0], source, controller, actor, ability.Effect, ref tally, ref changes);
            }
            else if (DeclaredAttackCount.Alone.Accepts(attacks.Count))
                AddLone(alone, attacks[0], source, controller, actor, ability.Effect, ref tally, ref changes);
            return;
        }

        if (ability.When is not TriggerDef.DeclaredGroup group) return;
        if (group.IsWhole)
            AddGroup(attacks, null, group, source, controller, actor, ability.Effect, attacks.Count, ref tally, ref changes);
        else if (targets is not null)
            foreach (var (target, partition) in targets)
                AddGroup(partition, target, group, source, controller, actor, ability.Effect, attacks.Count, ref tally, ref changes);
    }

    private static void AddLone(TriggerDef.AttacksAlone alone, AttackerDeclaration attack, Permanent source, Player controller,
        Player actor, EffectDef effect, ref CombatForecastTally tally, ref Dictionary<Permanent, AttackChange>? changes)
    {
        var (attacker, target) = attack;
        var matches = new WatchedSubjectMatches();
        if (!alone.Matches(attacker, target, source, controller, ref matches)) return;
        AddBodyChange(effect, source, controller, attacker, ref tally, ref changes);
        WatchedAttackValue.Weigh(effect, new(actor, controller, attacker.Controller,
            CreatureAttacksEvent.DefendingPlayerOf(target), null, attacker), source, attacker, target, ref tally);
    }

    private static void AddGroup(IReadOnlyList<AttackerDeclaration> partition, object? target, TriggerDef.DeclaredGroup group,
        Permanent source, Player controller, Player actor, EffectDef effect, int total,
        ref CombatForecastTally tally, ref Dictionary<Permanent, AttackChange>? changes)
    {
        if (!group.MatchesSide(actor, target, controller)) return;
        var required = group.Required(source);
        if (required is null && group.IsCompanionGroup) return;
        var count = group.Count;
        if (!count.Accepts(count.Measure(partition, static attack => attack.Attacker, source, controller, required?.Ref)))
            return;

        AddBodyChange(effect, source, controller, null, ref tally, ref changes);
        var change = TurnChangeRows.Of(effect);
        if (change is { Amount: null, Who: Affected.DeclaredAttackers })
        {
            foreach (var attack in partition)
                if (attack.Attacker == required || count.Includes(attack.Attacker, source, controller))
                    AddChange(attack.Attacker, ChangeOf(change, effect, source, controller, null), ref changes);
        }

        if (group.IsWhole && change is { Who: Affected.Each eachAttacker, Amount: null }
            && CountNoun.CurrentAttackers is Quantity.CountOf attackers && eachAttacker.Filter == attackers.Selector)
        {
            var changeValue = ChangeOf(change, effect, source, controller, null);
            foreach (var attack in partition) AddChange(attack.Attacker, changeValue, ref changes);
        }

        var defender = CreatureAttacksEvent.DefendingPlayerOf(target);
        var worth = new AttackInstructionWorth(actor, controller, null, defender, group.NamedPlayer(actor, target));
        if (effect is EffectDef.GainLife gain
            && gain.Amount.AsCounted is { Expression: var amount, Each: var each }
            && amount == CountNoun.CurrentAttackers && worth.Recipient(gain.Who) is { } recipient)
            tally.InstructionValue += LifeGainRiderPolicy.Worth(actor, recipient, total * (each ?? 1));
        else
            WatchedAttackValue.Weigh(effect, worth, source, null, target, ref tally, partition);
    }

    private static void AddBodyChange(EffectDef effect, Permanent source, Player controller, Permanent? attacker,
        ref CombatForecastTally tally, ref Dictionary<Permanent, AttackChange>? changes)
    {
        if (TurnChangeRows.Of(effect) is { } change && Subject(change.Who) is { } changed)
            AddChange(changed, ChangeOf(change, effect, source, controller, attacker), ref changes);
        else if (effect is EffectDef.PutCounters put && put.Counter == CounterType.PlusOnePlusOne
            && Subject(put.Who) is { } counted)
        {
            AddChange(counted, new(put.Count, put.Count), ref changes);
            tally.InstructionValue += CreatureSacrificeActivationPolicy.CounterBonus * put.Count;
        }

        Permanent? Subject(Affected who) =>
            who.CombatForecastObject(attacker, side: null, namedPlayer: null) as Permanent ?? who.FromSource(source);
    }

    private static AttackChange ChangeOf(TurnChange change, EffectDef effect, Permanent source, Player controller, Permanent? attacker)
    {
        var amount = effect is EffectDef.WhereX counted
            ? counted.BattlefieldAmount(new LiveScope(source, controller, source.ActiveEffects), attacker) ?? 0 : 1;
        return new(change.Power * amount, change.Toughness * amount, change.Keywords.Contains("Double strike"),
            change.Keywords.Contains("First strike"), change.Keywords.Contains("Lifelink"),
            change.Keywords.Contains("Indestructible"), change.Keywords.Contains("Menace"));
    }

    internal static void AddChange(Permanent attacker, AttackChange change, ref Dictionary<Permanent, AttackChange>? changes)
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
        foreach (var candidate in MinimumGroups(request, plan, forecast, defenders))
            if (Consider(candidate)) return best;

        foreach (var attacker in request.Eligible)
        foreach (var defender in request.DefendersFor(attacker, defenders))
        {
            if (defender is Player player && Consider(new CombatPlan([new(attacker, player)]))) return best;
        }
        return best;

        bool Consider(CombatPlan candidate)
        {
            var reward = forecast.Declaration(candidate.Attackers, out var changes);
            if (LifePayment.IsLethal(actor, reward.LifeCost) || !baseWatched && reward == default && changes is null) return false;
            if (request.CostOf(candidate) is not null || request.Check(candidate) is not null
                || forecast.KeepSafe(candidate).Attackers.Count != candidate.Attackers.Count) return false;
            var (score, defeats) = Score(candidate, reward, changes);
            var winsNow = opponents > 0 && defeats == opponents;
            if (!winsNow && (score <= bestScore || candidate.Attackers.Any(attack => TapsAnotherCreature(attack, reward))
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

        // A trigger that untaps the attacker preserves the same blocker as vigilance (CR 509.1a, 702.20b).
        bool TapsAnotherCreature(AttackerDeclaration attack, CombatForecastTally reward) =>
            !CombatAbilities.HasVigilance(attack.Attacker) && reward.UntappedAttackers?.Contains(attack.Attacker) != true
            && (baseReward.UntappedAttackers?.Contains(attack.Attacker) == true
                || plan.Attackers.All(first => first.Attacker != attack.Attacker));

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

    private static IEnumerable<CombatPlan> MinimumGroups(AttackRequest request, CombatPlan plan,
        WatchedCombatForecast forecast, IReadOnlyList<object> defenders)
    {
        Permanent[]? byCost = null;
        foreach (var (group, source, controller) in forecast.CountedGroups())
        {
            if (controller != request.Attacker || group.AtLeast <= 1 && !group.IsCompanionGroup) continue;
            var count = group.Count;
            var required = group.Required(source);
            if (required is null && group.IsCompanionGroup) continue;
            if (group.IsWhole && !group.MatchesSide(request.Attacker, null, controller)) continue;
            foreach (var defender in defenders.OfType<Player>())
            {
                if (!group.IsWhole && !group.MatchesSide(request.Attacker, defender, controller)) continue;
                List<AttackerDeclaration> kept = count.Exact ? [] : [.. plan.Attackers];
                var cohort = group.IsWhole ? kept : kept.Where(attack => attack.DefendingPlayerOrPlaneswalker == defender).ToList();
                if (count.Accepts(count.Measure(cohort, static attack => attack.Attacker, source, controller, required?.Ref)))
                    continue;
                var sent = kept.Select(attack => attack.Attacker).ToHashSet();
                if (required is not null && !sent.Contains(required))
                {
                    if (!request.Eligible.Contains(required) || !request.DefendersFor(required, defenders).Contains(defender))
                        continue;
                    kept.Add(new(required, defender));
                    sent.Add(required);
                }

                var remaining = count.Minimum - cohort.Count(attack => attack.Attacker != required
                    && count.Includes(attack.Attacker, source, controller));
                if (remaining > 0)
                    byCost ??= [.. request.Eligible.OrderBy(SacrificeTradePolicy.GiveUpValue)];
                foreach (var attacker in byCost ?? [])
                {
                    if (remaining <= 0) break;
                    if (sent.Contains(attacker) || !count.Includes(attacker, source, controller)
                        || !request.DefendersFor(attacker, defenders).Contains(defender)) continue;
                    kept.Add(new(attacker, defender));
                    remaining--;
                }
                if (remaining <= 0) yield return new CombatPlan(kept);
            }
        }
    }
}
