using Majik.Bot.Combat;
using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Bot.Search;

internal static partial class DrawRule
{
    public static CombatPlan KeepAttackersHome(GameContext ctx, CombatPlan plan)
    {
        var self = ctx.Self;
        if (plan.Attackers.Count == 0 || self.Game?.Services.Triggers is not { } manager
            || manager.CombatForecastTriggers.Count == 0 || Library(self) >= UpkeepForecastLimit || Saved(self)) return plan;

        List<TriggeredAbility>? candidates = null;
        foreach (var trigger in manager.CombatForecastTriggers)
            if (trigger.Source is Permanent { IsPresentOnBattlefield: true } source
                && ReferenceEquals(source.Controller, self) && trigger.IsActiveFace()
                // Its mode is chosen as it goes on the stack, and another mode need not draw (CR 603.3c, 700.2b).
                && trigger.OptionalPrompt is null
                && trigger.DefinedEffect is { } effect
                && effect is not (EffectDef.Modal or EffectDef.PlayersDraw { MayDraw: true })
                && effect.CardsTakenFromLibrary(
                    new LibraryTakeProbe(self, source, 0, ctx, [], DrawsOnly: true) { TriggeringAmount = 1 }, self) > 0)
                (candidates ??= []).Add(trigger);
        return candidates is null ? plan : TrimAttack(ctx, plan, manager, candidates);
    }

    private static CombatPlan TrimAttack(GameContext ctx, CombatPlan plan, TriggerManager manager,
        IReadOnlyList<TriggeredAbility> candidates)
    {
        var self = ctx.Self;
        var cards = Library(self) - Pending(ctx, self, null);
        // Preview events are never published and never advance the live game's clock.
        using var clock = LogicalClockScope.Push(new LogicalClock());
        bool? alreadyLoses = null;
        var replacements = self.Replacements?.Registered<DamageIntent>().Count ?? 0;
        var hasReplacementOrder = replacements > 1;
        (bool Unsafe, int Draws) Assess(CombatPlan proposed)
        {
            var declared = DeclarationDraws(ctx, manager, candidates, proposed);
            var most = 0;
            if (replacements == 0)
            {
                // No block adds a hit or damage to a player (CR 509.1h, 510.1c). When every hit landing on players who all
                // live leaves enough cards, no block has to be tried. A shared prevention shield could be spent elsewhere.
                var all = new List<ForecastStep>(declared);
                if (proposed.Attackers.Count > 0)
                    AppendCombatSteps(ctx, manager, candidates, proposed, [], all, greatest: false, allLive: true);
                most = DrawsOf(all);
                if (most == 0 || Forecast(ctx, self, null, [], cards, all) == DrawOutcome.Survives) return (false, most);
                most = 0;
            }

            foreach (var blocks in PossibleBlocks(proposed))
            foreach (var greatest in hasReplacementOrder ? BothDamagePreferences : LeastDamageOnly)
            {
                var steps = new List<ForecastStep>(declared);
                if (proposed.Attackers.Count > 0)
                    AppendCombatSteps(ctx, manager, candidates, proposed, blocks, steps, greatest);
                var count = DrawsOf(steps);
                if (count == 0) continue;
                most = Math.Max(most, count);
                var result = Forecast(ctx, self, null, [], cards, steps);
                if (RisksLoss(ctx, self, cards, result, ref alreadyLoses))
                    return (true, most);
            }
            return (false, most);
        }

        int DrawsOf(List<ForecastStep> steps) =>
            steps.Sum(step => step.Draw is { } draw ? draw.Effect.CardsTakenFromLibrary(draw.Probe, self) : 0);

        while (Assess(plan).Unsafe)
        {
            CombatPlan? best = null;
            (bool Unsafe, int Draws, int PowerLost) bestScore = default;
            // The engine still judges goad and other requirements (CR 508.1d).
            var request = ctx.AttackDeclaration;
            for (var i = 0; i < plan.Attackers.Count; i++)
            {
                var smaller = new CombatPlan([.. plan.Attackers.Where((_, index) => index != i)]);
                if (request?.Check(smaller) is not null) continue;
                var assessment = Assess(smaller);
                var score = (assessment.Unsafe, assessment.Draws, OpponentThreat.AttackDamage(plan.Attackers[i].Attacker));
                if (best is null || score.CompareTo(bestScore) < 0)
                {
                    best = smaller;
                    bestScore = score;
                }
            }
            if (best is null) return request?.Check(CombatPlan.None) is null ? CombatPlan.None : plan;
            plan = best;
            if (!bestScore.Unsafe) break;
        }
        return plan;
    }

    private static ReadOnlySpan<bool> BothDamagePreferences => [false, true];
    private static ReadOnlySpan<bool> LeastDamageOnly => [false];

    private static bool IsHit(TriggeredAbility trigger) =>
        trigger.Condition.EventType == typeof(CombatDamageDealtEvent) || trigger.Condition.EventType == typeof(CreaturesHitPlayer);

    private static List<ForecastStep> DeclarationDraws(GameContext ctx, TriggerManager manager,
        IReadOnlyList<TriggeredAbility> candidates, CombatPlan plan)
    {
        List<ForecastStep> steps = [];
        if (plan.Attackers.Count == 0 || candidates.All(IsHit)) return steps;
        var firings = new List<(TriggeredAbility, ForecastDraw)>();
        foreach (var occurrence in CombatState.PreviewDeclaration(ctx.Self, plan))
            MatchDraws(occurrence, ctx, manager, candidates, firings);
        AddDraws(steps, firings);
        return steps;
    }

    private static void MatchDraws(GameEvent occurrence, GameContext ctx, TriggerManager manager,
        IReadOnlyList<TriggeredAbility> candidates, List<(TriggeredAbility Trigger, ForecastDraw Draw)> firings)
    {
        foreach (var trigger in candidates)
            if (manager.PreviewCombatTrigger(trigger, occurrence) is { } firing)
                firings.Add((trigger, new ForecastDraw(new LibraryTakeProbe(ctx.Self, (ICard)trigger.Source,
                    0, ctx, [], DrawsOnly: true) { TriggeringAmount = firing.Amount, TriggeringPlayer = firing.Player },
                    trigger.DefinedEffect!)));
    }

    private static void AddDraws(List<ForecastStep> steps, List<(TriggeredAbility Trigger, ForecastDraw Draw)> firings)
    {
        // Match the live bot's trigger order. The last added resolves first (CR 603.3b).
        foreach (var firing in firings.OrderByDescending(f => TriggerOrderPolicy.ScoreTrigger(f.Trigger))
                     .ThenByDescending(f => f.Trigger.Timestamp))
            steps.Add(new ForecastStep(firing.Draw));
    }

    private static IEnumerable<IReadOnlyList<BlockerDeclaration>> PossibleBlocks(CombatPlan plan)
    {
        var fronts = plan.Attackers
            .Select(attack => (attack.Attacker, Defender: CreatureAttacksEvent.DefendingPlayerOf(attack.DefendingPlayerOrPlaneswalker)))
            .Where(attack => attack.Defender is not null).GroupBy(attack => attack.Defender!);
        var requests = new List<BlockRequest>();
        foreach (var front in fronts)
        {
            var effects = front.Key.Game?.Services.Effects;
            var attackers = front.Select(attack => attack.Attacker).ToArray();
            var blockers = CombatDeclarationRules.EligibleBlockers(front.Key, effects);
            if (blockers.Count == 0) continue;
            requests.Add(new BlockRequest(front.Key, attackers, blockers, effects, front.Key.Game?.Services.AttackRestrictions));
        }

        // The least the defenders must block settles most unsafe attacks before any other block is listed.
        yield return requests.SelectMany(request => request.Default.Blockers).ToArray();
        if (requests.Count == 0) yield break;

        var choices = new List<IReadOnlyList<BlockPlan>>();
        foreach (var request in requests)
        {
            var (attackers, blockers) = (request.Attackers, request.Eligible);
            var plans = BlockCombatEval.ForecastPlans(request.Defender, attackers, blockers).ToList();
            var memo = new BlockLegalityMemo();
            var survive = SurvivalBlocks.Complete(request.Defender, attackers, [], blockers, memo);
            var survival = request.Repair(new BlockPlan(survive));
            if (survival.Blockers.Count > 0) plans.Insert(1, survival);
            foreach (var att in attackers.Where(CombatAbilities.HasTrample))
            {
                List<BlockerDeclaration> gang = [];
                var left = blockers.OrderByDescending(blocker => blocker.GetEffectiveToughness()).ToList();
                while (SurvivalBlocks.TryBlock(att, gang, left, memo))
                    if (gang.Count > 2 && request.Check(new BlockPlan(gang)) is null)
                        plans.Add(new BlockPlan(gang.ToArray()));
            }
            choices.Add(plans);
        }

        // Cover the legal no-block/default and survival answers, and reuse the combat
        // search's bounded alternatives. Independent seats may choose different answers (CR 802.4).
        const int combinations = 120;
        yield return choices.SelectMany(plans => plans.Count > 1 ? plans[1].Blockers : plans[0].Blockers).ToArray();
        foreach (var blocks in Combine(0, []).Take(combinations)) yield return blocks;

        IEnumerable<IReadOnlyList<BlockerDeclaration>> Combine(int seat, IReadOnlyList<BlockerDeclaration> existing)
        {
            if (seat == choices.Count)
            {
                yield return existing;
                yield break;
            }
            foreach (var choice in choices[seat])
                foreach (var blocks in Combine(seat + 1, [.. existing, .. choice.Blockers]))
                    yield return blocks;
        }
    }

    private static void AppendCombatSteps(GameContext ctx, TriggerManager manager, IReadOnlyList<TriggeredAbility> candidates,
        CombatPlan plan, IReadOnlyList<BlockerDeclaration> blocks, List<ForecastStep> steps, bool greatest,
        bool allLive = false)
    {
        var attacking = plan.Attackers.ToDictionary(a => a.Attacker, a => a.DefendingPlayerOrPlaneswalker);
        var replace = ctx.Self.Replacements?.PreviewProposedDamageSequence(greatest);
        List<CombatDamageDealtEvent> early = [];
        List<CombatDamageDealtEvent> regular = [];
        BlockCombatEval.ProjectDamage(new BlockPlan(blocks), [.. attacking.Keys], projection: new(
            (source, recipient, amount, first) =>
                Preview(source, amount, first, creature: recipient) is { TargetCreature: { } target } hit
                && ReferenceEquals(target, recipient) ? hit.Amount : 0,
            (attacker, amount, first) =>
            {
                var target = attacking[attacker] as Player;
                if (target is null && attacking[attacker] is Permanent walker && walker.IsEffectivePlaneswalker()
                    && CombatAbilities.HasKeyword(attacker, "Trample over planeswalkers"))
                {
                    target = walker.Controller;
                    amount -= walker.GetEffectiveLoyalty() ?? 0;
                }
                if (target is null || amount <= 0 || !first && !allLive && EarlyHarmTo(target).Kills(target)) return;
                if (Preview(attacker, amount, first, player: target) is { TargetPlayer: { } hit, Amount: > 0 } damage)
                    (first ? early : regular).Add(new CombatDamageDealtEvent(attacker, hit, damage.Amount, first));
            }));
        AppendStrike(early);
        AppendStrike(regular);

        OpponentThreat.Harm EarlyHarmTo(Player player)
        {
            var harm = new OpponentThreat.Harm();
            foreach (var hit in early)
                if (ReferenceEquals(hit.TargetPlayer, player)) harm += HarmOfHit(hit);
            return harm;
        }

        DamageIntent? Preview(Permanent source, int amount, bool first, Player? player = null, Permanent? creature = null)
        {
            var hit = new DamageIntent(source, amount, TargetCreature: creature, TargetPlayer: player)
                { IsCombatDamage = true, SourceInfo = DamageSourceInfo.Of(source) };
            return replace is null ? hit : replace(hit, null, first ? 1 : 2);
        }

        void AppendStrike(List<CombatDamageDealtEvent> hits)
        {
            // CR 510.2, 510.4, 603.2c. Group hits once per defending player in each damage step.
            if (hits.Count == 0) return;
            if (!allLive) steps.Add(new ForecastStep(Hits: hits));
            var firings = new List<(TriggeredAbility, ForecastDraw)>();
            foreach (var hit in hits) MatchDraws(hit, ctx, manager, candidates, firings);
            foreach (var group in hits.GroupBy(hit => hit.TargetPlayer!))
                MatchDraws(CreaturesHitPlayer.Preview(ctx.Self, group.Key, [.. group]), ctx, manager, candidates, firings);
            AddDraws(steps, firings);
        }
    }
}
