using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Players.Agents;

/// <summary>Public consequences of a complete block proposal (CR 509.3, 603.2c).</summary>
internal sealed class BlockChangeValue : CombatForecastRule
{
    private const int PlentyOfLife = 10;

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
            var taken = DamageTo(actor, subject, source, amount.Value);
            tally.SubjectDamage += taken;
            tally.Deathtouch |= taken > 0 && CombatAbilities.HasDeathtouch(source);
        }
        if (frame.Effect is EffectDef.GainLife { Amount: QuantityDef.Fixed gain, Who: null } && trigger.Controller == actor)
            tally.InstructionValue += gain.Value;
    }

    internal static bool BlockLoses(Player actor, Permanent blocker, Permanent attacker) =>
        actor.Game?.Services.Triggers.HasBlockChangeListeners == true
        && LifeCostOf(actor, [new(blocker, attacker)]) >= actor.LifeTotal;

    internal static int LifeCostOf(Player actor, IReadOnlyList<BlockerDeclaration> blocks,
        IReadOnlyList<Permanent>? attackers = null, StandingDamageForecast.CombatPreview? preview = null,
        Action<Permanent, object, int>? recordArrival = null)
    {
        if (actor.Game?.Services.Triggers is not { HasBlockChangeListeners: true } manager) return 0;
        var byBlocker = blocks.ToLookup(pair => pair.Blocker, pair => pair.Attacker);
        var byAttacker = blocks.ToLookup(pair => pair.Attacker, pair => pair.Blocker);
        preview ??= StandingDamageForecast.Preview(actor, static _ => false, includeBlockTriggers: true);
        var cost = 0;
        foreach (var trigger in manager.CombatForecastTriggers)
        {
            if (trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || trigger.Definition is not { When: TriggerDef.BlockChange words, If: null } frame
                || frame.Optional && !Instance.IncludesOptional(frame.Effect)
                || !trigger.IsActiveFace() || !source.EffectiveAbilities.Contains(trigger)) continue;
            if (words.Includes(Kind.Blocks))
                foreach (var group in byBlocker) Add(group.Key, group);
            if (words.Includes(Kind.BecomesBlocked))
                foreach (var group in byAttacker) Add(group.Key, group);
            if (words.Kind == Kind.Unblocked && attackers is not null)
                foreach (var attacker in attackers)
                    if (!byAttacker.Contains(attacker) && CombatStatus.Of(attacker)?.IsBlocked(attacker) != true)
                        Add(attacker, []);

            void Add(Permanent subject, IEnumerable<Permanent> opposite)
            {
                if (!words.IncludesSubject(subject, source, trigger.Controller)
                    || !words.Subject.MatchesFilter(subject, source, trigger.Controller, atDeclaration: true)) return;
                if (words.PerPair)
                {
                    foreach (var partner in opposite)
                        if (words.MatchesOpposite(partner, source, trigger.Controller))
                            cost += LifeCost(actor, source, trigger.Controller,
                                words.NamesPartner(frame.Effect) ? partner : subject, frame.Effect, preview, recordArrival);
                }
                else if (words.Opposite is null || opposite.Any(other => words.MatchesOpposite(other, source, trigger.Controller)))
                    cost += LifeCost(actor, source, trigger.Controller, subject, frame.Effect, preview, recordArrival);
            }
        }
        return cost;
    }

    internal static BlockPlan Choose(GameContext ctx, BlockRequest request, BlockPlan plan)
    {
        var actor = ctx.Self;
        plan = DelayedCombatValue.Choose(request, plan);
        if (actor.Game?.Services.Triggers.HasBlockChangeListeners != true || request.Eligible.Count == 0
            || plan.Blockers.Count == 0) return plan;

        var initial = Score(plan);
        if (initial.TriggerCost <= 0) return plan;
        var best = plan;
        var bestScore = initial;
        // The blockers of one attacker go together: a part of a group would only die.
        foreach (var group in plan.Blockers.GroupBy(pair => pair.Attacker, pair => pair.Blocker))
            GiveUp(pair => pair.Attacker == group.Key, Gain(actor, group.Key, [.. group]));
        if (bestScore.LifeCost < actor.LifeTotal) return best;

        // Fewer blockers can still hold a lethal attacker and cost less life.
        foreach (var assignment in plan.Blockers) GiveUp(pair => pair == assignment, gain: 0);
        if (bestScore.LifeCost < actor.LifeTotal) return best;
        return request.Check(BlockPlan.None) is null && Score(BlockPlan.None).LifeCost < actor.LifeTotal ? BlockPlan.None : plan;

        void GiveUp(Func<BlockerDeclaration, bool> blocks, int gain)
        {
            var without = new BlockPlan(best.Blockers.Where(pair => !blocks(pair)).ToArray());
            if (without.Blockers.Count == best.Blockers.Count || request.Check(without) is not null) return;
            var score = Score(without);
            var saved = bestScore.LifeCost - score.LifeCost;
            if (score.TriggerCost >= bestScore.TriggerCost || saved <= 0) return;
            // A won creature is worth its size in life, and less the closer the block's price brings the player to 0.
            var left = actor.LifeTotal - bestScore.LifeCost;
            if (left > 0 && saved * PlentyOfLife < gain * Math.Min(left, PlentyOfLife)) return;
            best = without;
            bestScore = score;
        }

        (int LifeCost, int TriggerCost) Score(BlockPlan current)
        {
            var forecast = CombatExchangeForecast.Play(actor, request.Attackers, current, priceBlocks: true);
            var incoming = forecast.Hits.Where(hit => hit.Recipient == actor).Sum(hit => hit.Amount);
            return (forecast.BlockLifeCost + incoming, forecast.BlockLifeCost);
        }
    }

    private static int Gain(Player defender, Permanent attacker, Permanent[] blockers)
    {
        var plan = new BlockPlan([.. blockers.Select(blocker => new BlockerDeclaration(blocker, attacker))]);
        var departures = CombatExchangeForecast.Play(defender, [attacker], plan).Departures;
        if (!departures.Contains(attacker)) return 0;
        var lost = blockers.Where(departures.Contains).Select(Size).DefaultIfEmpty().Max();
        return Math.Max(0, Size(attacker) - lost);

        static int Size(Permanent creature) => creature.GetEffectivePower() + creature.GetEffectiveToughness();
    }

    private static int LifeCost(Player actor, Permanent source, Player controller, Permanent named, EffectDef effect,
        StandingDamageForecast.CombatPreview? preview = null, Action<Permanent, object, int>? recordArrival = null)
    {
        if (effect is EffectDef.Instructions joined)
            return joined.Steps.Sum(step => LifeCost(actor, source, controller, named, step, preview, recordArrival));

        if (effect is EffectDef.GainLife { Amount: QuantityDef.Fixed gain, Who: null } && controller == actor)
            return -(actor.Replacements?.PreviewLifeGain(actor, gain.Value, minimum: true) ?? gain.Value);

        var cost = 0;
        if (effect is EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController, Amount: QuantityDef.Fixed loss }
            && named.Controller == actor)
            cost = loss.Value;
        if (effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController, Amount: QuantityDef.Fixed amount }
            && named.Controller is { } recipient && (recipient == actor || recordArrival is not null))
        {
            var hit = preview?.Invoke(source, recipient, amount.Value, null, null) ?? DamageHit(actor, recipient, source, amount.Value);
            if (hit is { Target: { } arrived, Amount: > 0 })
                recordArrival?.Invoke(source, arrived, hit.Amount);
            if (hit.Target == actor) cost = hit.Amount;
        }
        return cost > 0 && actor.Replacements?.Prohibits(new LifeLossIntent(actor, cost)) != true ? cost : 0;
    }

    private static int DamageTo(Player actor, object target, Permanent dealer, int amount)
    {
        var hit = DamageHit(actor, target, dealer, amount);
        return ReferenceEquals(hit.Target, target) ? hit.Amount : 0;
    }

    internal static (object? Target, int Amount) DamageHit(Player actor, object target, Permanent dealer, int amount)
    {
        if (actor.Replacements is not { } bus || !bus.MayReplaceDamageTo(target))
            return (target, Protection.IsProtectedFrom(target, dealer) ? 0 : amount);
        if (DamageFunnel.IntentFor(target, amount, dealer, combat: false) is not { } hit) return (target, 0);
        return bus.PreviewSingleDamage(hit, greatest: true) is { } dealt ? (dealt.Target, dealt.Amount) : (target, 0);
    }
}
