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

    internal static bool BlockLoses(Player actor, Permanent blocker, Permanent attacker)
    {
        if (actor.Game?.Services.Triggers is not { HasBlockChangeListeners: true } manager) return false;
        var cost = 0;
        var triggers = manager.CombatForecastTriggers;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || trigger.Definition is not { When: TriggerDef.BlockChange words, If: null } frame
                || frame.Optional && !Instance.IncludesOptional(frame.Effect)
                || !trigger.IsActiveFace() || !source.EffectiveAbilities.Contains(trigger)) continue;
            var matches = new WatchedSubjectMatches();
            if (words.Includes(Kind.Blocks)) Add(blocker, attacker);
            if (words.Includes(Kind.BecomesBlocked)) Add(attacker, blocker);

            void Add(Permanent subject, Permanent other)
            {
                if (words.IncludesSubject(subject, source, trigger.Controller)
                    && words.MatchesOpposite(other, source, trigger.Controller)
                    && matches.For(words.Subject, subject, source, trigger.Controller, atDeclaration: true))
                    cost += LifeCost(actor, source, trigger.Controller,
                        words.PerPair && words.NamesPartner(frame.Effect) ? other : subject, frame.Effect);
            }
        }
        return cost >= actor.LifeTotal;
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
                                    words.NamesPartner(frame.Effect) ? partner : subject, frame.Effect);
                    }
                    else if (words.Opposite is null || opposite.Any(other => words.MatchesOpposite(other, source, trigger.Controller)))
                        cost += LifeCost(actor, source, trigger.Controller, subject, frame.Effect);
                }
            }
            if (StandingDamageForecast.Active(actor))
            {
                var hits = CombatExchangeForecast.Play(actor, attacks, current).Hits;
                return (cost + hits.Where(hit => hit.Recipient == actor).Sum(hit => hit.Amount), cost);
            }

            var incoming = 0;
            var changes = BlockKeywordForecast.ForPlan(current.Blockers);
            foreach (var attacker in attacks)
            {
                if (ctx.Combat?.DefenderOf(attacker) is Permanent) continue;
                var blockers = byAttacker[attacker];
                var through = !blockers.Any() && ctx.Combat?.IsBlocked(attacker) != true ? attacker.CombatDamagePower()
                    : CombatAbilities.HasTrample(attacker)
                        ? Math.Max(0, attacker.CombatDamagePower() + (changes?.GetValueOrDefault(attacker).DamageOf(attacker) ?? 0)
                            - blockers.Sum(b => Math.Max(0, b.GetEffectiveToughness() - b.MarkedDamage
                                + (changes?.GetValueOrDefault(b).Toughness ?? 0))))
                        : 0;
                incoming += through * (CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1);
            }
            return (cost + incoming, cost);
        }
    }

    private static int LifeCost(Player actor, Permanent source, Player controller, Permanent named, EffectDef effect)
    {
        if (effect is EffectDef.Instructions joined)
            return joined.Steps.Sum(step => LifeCost(actor, source, controller, named, step));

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
