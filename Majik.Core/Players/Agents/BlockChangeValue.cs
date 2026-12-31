using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Players.Agents;

/// <summary>Public consequences of a complete block proposal (CR 509.3, 603.2c).</summary>
internal sealed class BlockChangeValue : CombatForecastRule
{
    internal static BlockChangeValue Instance { get; } = new();

    internal override bool IncludesOptional(EffectDef effect) => effect is EffectDef.GainLife { Who: null };

    internal override void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally)
    {
        if (trigger.Source is not Permanent source
            || trigger.Definition is not { When: TriggerDef.BlockChange { Kind: Kind.AttacksOrBlocks } when } frame
            || !when.IncludesSubject(subject, source, trigger.Controller)
            || !matches.For(when.Subject, subject, source, trigger.Controller, atDeclaration: true)) return;
        tally.LifeCost += LifeCost(actor, source, trigger.Controller, subject, frame.Effect);
        if (frame.Effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanent, Amount: QuantityDef.Fixed amount })
        {
            tally.SubjectDamage += DamageTo(actor, subject, source, amount.Value);
            tally.Deathtouch |= CombatAbilities.HasDeathtouch(source);
        }
        if (frame.Effect is EffectDef.GainLife { Amount: QuantityDef.Fixed gain, Who: null } && trigger.Controller == actor)
            tally.InstructionValue += gain.Value;
    }

    internal static BlockPlan Choose(GameContext ctx, BlockRequest request, BlockPlan plan)
    {
        var actor = ctx.Self;
        if (actor.Game?.Services.Triggers is not { HasBlockChangeListeners: true } manager
            || request.Eligible.Count == 0) return plan;
        var watchers = manager.CombatForecastTriggers.Where(trigger => trigger.Definition is
            { When: TriggerDef.BlockChange, If: null }
            && trigger.Source is Permanent { IsPresentOnBattlefield: true } source
            && trigger.IsActiveFace() && source.EffectiveAbilities.Contains(trigger)).ToArray();
        if (watchers.Length == 0) return plan;

        plan = AddProfitablePumpBlocks(plan);
        if (plan.Blockers.Count == 0) return plan;

        var initial = Score(plan);
        if (initial.TriggerCost <= 0) return plan;
        var best = plan;
        var bestScore = initial;
        foreach (var assignment in plan.Blockers)
        {
            var without = new BlockPlan(best.Blockers.Where(pair => pair != assignment).ToArray());
            if (without.Blockers.Count == best.Blockers.Count || request.Check(without) is not null) continue;
            var score = Score(without);
            if (score.TriggerCost >= bestScore.TriggerCost || score.LifeCost >= actor.LifeTotal
                || score.LifeCost >= bestScore.LifeCost) continue;
            best = without;
            bestScore = score;
        }
        if (bestScore.LifeCost >= actor.LifeTotal && request.Check(BlockPlan.None) is null
            && Score(BlockPlan.None).LifeCost < actor.LifeTotal) return BlockPlan.None;
        return best;

        BlockPlan AddProfitablePumpBlocks(BlockPlan current)
        {
            var pumps = watchers.Where(trigger => !trigger.Definition!.Optional && trigger.Definition.Effect is EffectDef.ModifyPt
                { Who: Affected.ThisObject or Affected.TriggeringPermanent, Toughness: QuantityDef.Fixed }).ToArray();
            if (pumps.Length == 0) return current;

            foreach (var attacker in request.Attackers)
            {
                if (current.Blockers.Any(pair => pair.Attacker == attacker) || ctx.Combat?.IsBlocked(attacker) == true
                    || CombatAbilities.HasDeathtouch(attacker)) continue;
                var incoming = attacker.CombatDamagePower() * (CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1);
                foreach (var blocker in request.Eligible)
                {
                    if (current.Blockers.Any(pair => pair.Blocker == blocker) || !BlockLegality.CanBlock(blocker, attacker, request.Effects)
                        || DamageEventCombatRisk.BlockLoses(actor, blocker, attacker)) continue;
                    var toughness = BlockKeywordForecast.BlockerToughness(blocker, attacker) - blocker.MarkedDamage;
                    if (toughness > incoming) continue;
                    var change = 0;
                    foreach (var trigger in pumps)
                    {
                        var frame = trigger.Definition!;
                        var words = (TriggerDef.BlockChange)frame.When;
                        var source = (Permanent)trigger.Source;
                        var pump = (EffectDef.ModifyPt)frame.Effect;
                        var named = pump.Who is Affected.ThisObject ? source
                            : words.PrintedReference is not null && words.PerPair ? attacker : blocker;
                        if (named != blocker || !words.Includes(Kind.Blocks) || !words.IncludesSubject(blocker, source, trigger.Controller)
                            || !words.Subject.MatchesFilter(blocker, source, trigger.Controller, atDeclaration: true)
                            || !words.MatchesOpposite(attacker, source, trigger.Controller)) continue;
                        change += ((QuantityDef.Fixed)pump.Toughness).Value;
                    }
                    if (toughness + change <= incoming) continue;
                    var candidate = new BlockPlan([.. current.Blockers, new(blocker, attacker)]);
                    if (request.Check(candidate) is not null || request.CostOf(candidate)?.Generic != request.CostOf(current)?.Generic
                        || Score(candidate).LifeCost >= actor.LifeTotal) continue;
                    current = candidate;
                    break;
                }
            }
            return current;
        }

        (int LifeCost, int TriggerCost) Score(BlockPlan current)
        {
            var cost = 0;
            var byBlocker = current.Blockers.ToLookup(pair => pair.Blocker, pair => pair.Attacker);
            var byAttacker = current.Blockers.ToLookup(pair => pair.Attacker, pair => pair.Blocker);
            var attacks = request.Attackers;
            foreach (var trigger in watchers)
            {
                var frame = trigger.Definition!;
                var words = (TriggerDef.BlockChange)frame.When;
                var source = (Permanent)trigger.Source;
                if (words.Includes(Kind.Blocks))
                    foreach (var group in byBlocker) Add(group.Key, group);
                if (words.Includes(Kind.BecomesBlocked))
                    foreach (var group in byAttacker) Add(group.Key, group);
                if (words.Kind == Kind.Unblocked)
                    foreach (var attacker in attacks)
                        if (!byAttacker.Contains(attacker) && ctx.Combat?.IsBlocked(attacker) != true)
                            Add(attacker, []);

                void Add(Permanent subject, IEnumerable<Permanent> opposite)
                {
                    var matches = new WatchedSubjectMatches();
                    if (!words.IncludesSubject(subject, source, trigger.Controller)
                        || !matches.For(words.Subject, subject, source, trigger.Controller, atDeclaration: true)) return;
                    if (words.PerPair)
                    {
                        foreach (var partner in opposite)
                            if (words.MatchesOpposite(partner, source, trigger.Controller))
                                cost += LifeCost(actor, source, trigger.Controller,
                                    words.PrintedReference is null ? subject : partner, frame.Effect);
                    }
                    else if (words.Opposite is null || opposite.Any(other => words.MatchesOpposite(other, source, trigger.Controller)))
                        cost += LifeCost(actor, source, trigger.Controller, subject, frame.Effect);
                }
            }
            var incoming = 0;
            foreach (var attacker in attacks)
            {
                if (ctx.Combat?.DefenderOf(attacker) is Permanent) continue;
                var blockers = byAttacker[attacker];
                var through = !blockers.Any() && ctx.Combat?.IsBlocked(attacker) != true ? attacker.CombatDamagePower()
                    : CombatAbilities.HasTrample(attacker)
                        ? Math.Max(0, attacker.CombatDamagePower() - blockers.Sum(b => Math.Max(0, b.GetEffectiveToughness() - b.MarkedDamage)))
                        : 0;
                incoming += through * (CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1);
            }
            return (cost + incoming, cost);
        }
    }

    private static int LifeCost(Player actor, Permanent source, Player controller, Permanent named, EffectDef effect)
    {
        if (effect is EffectDef.GainLife { Amount: QuantityDef.Fixed gain, Who: null } && controller == actor)
            return -(actor.Replacements?.PreviewLifeGain(actor, gain.Value, minimum: true) ?? gain.Value);

        if (named.Controller != actor) return 0;
        var cost = 0;
        if (effect is EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController, Amount: QuantityDef.Fixed loss })
            cost = loss.Value;
        if (effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController, Amount: QuantityDef.Fixed amount })
            cost = DamageTo(actor, actor, source, amount.Value);
        return cost > 0 && actor.Replacements?.Prohibits(new LifeLossIntent(actor, cost)) != true ? cost : 0;
    }

    private static int DamageTo(Player actor, object target, Permanent dealer, int amount)
    {
        if (DamageFunnel.IntentFor(target, amount, dealer, combat: false) is not { } hit) return 0;
        var bus = actor.Game?.Services.Replacements;
        var result = bus?.Has<DamageIntent>() == true ? bus.PreviewDamageSequence(greatest: true)(hit) : hit;
        return result is { } dealt && (dealt.TargetCreature == target || dealt.TargetPlayer == target) ? dealt.Amount : 0;
    }
}
