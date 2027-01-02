using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Heuristic;

/// <summary>Ranks legal candidates when the strategy's target rules pass.</summary>
internal static class ClientTargetRanking
{
    internal static IReadOnlyList<object> Pick(GameContext ctx, Player self, TargetRequest request, IBotDecisionSink? sink)
    {
        var delayed = request.Effect is Majik.Core.Definitions.EffectDef.ExileThenReturn;

        if (request is { SourceIsSpell: not false, CopyRetarget: null }
            && ctx.Stack.LatestCastBy(self)?.Card is { } aura
            && WatchedDamageTargets.DefensiveLifeHost(aura, self, request) is { } host) return [host];
        var effect = TargetEffect.OfRequest(ctx, self, request);
        // A synthesized pool's label defaults all aim at the opponent: a spell
        // that helps its target is ranked within the pool instead.
        // An optional harmful pick ("any number of target players" of an
        // ability, CR 115.1d) has no required target to default: it is ranked
        // within the pool, or the bot would choose nobody. So is an optional
        // pick that gets the bot's own card back ("up to three target land
        // cards from your graveyard", BotIntent.Tutor).
        // A request carrying the amount of damage to this slot can rank a lethal hit against damage to a player.
        // An Aura or Equipment whose bonus asks about its bearer is judged on each candidate as well.
        var attachment = StaticBearerPolicy.For(ctx, request);
        var watchedLand = StateChangeTargets.IsLandAura(ctx, request);
        var combatWard = TargetEffect.IsCombatWardCast(ctx, request);
        var labelDefaults = request.CandidatesSynthesized && attachment is null && effect.Polarity != TargetPolarity.Beneficial
            && !watchedLand && request.PreviewedDamage is null && !combatWard && !effect.SwitchesPowerAndToughness
            && !(request.Effect is not null && effect.Damage > 0)
            && !(request.MinTargets == 0 && request.Intent is BotIntent.Removal or BotIntent.Tutor);
        if (request.LegalCandidates.Count == 0 || labelDefaults)
        {
            // Empty candidate pool + a REQUIRED target: card binders that lack a
            // candidate-gathering pass (e.g. the damage-any spell templates build
            // TargetRequest("any target", 1, 1, []) with no target filter)
            // would otherwise make every targeted cast illegal — CR 601.2c's
            // min-cardinality check throws and TurnDriver rotates the spell back
            // into hand. Synthesize engine-side defaults from the request label,
            // mirroring HeuristicBotAgent's empty-candidate fallback, so the bot
            // (live seats, sandbox opponents and rollouts alike) can actually
            // complete targeted instant/sorcery casts. MinTargets == 0 keeps the
            // historical empty pick — nothing is required, choose nothing.
            return request.MinTargets > 0
                ? SynthesizeDefaults(ctx, self, request)
                : Array.Empty<object>();
        }

        // Score every candidate so we can both rank-pick and emit alternatives.
        var threat = Threat(ctx, self);
        var weights = new Lazy<IReadOnlyDictionary<Player, double>>(() => threat ?? OpponentThreat.Weights(ctx, self));
        var graveyardReturn = GraveyardReturnPolicy.ForTarget(request);
        var helpfulCast = CastJudge.HelpfulSpellBeingAimed(ctx, request);
        var observed = TurnChangePolicy.ObserveTarget(request, ctx);
        var aim = new AimForecast(ctx, request);
        var scored = request.LegalCandidates
            .Select(c =>
            {
                var price = aim.Of(c);
                if (AimForecast.Ruins(ctx, c, price, request.PreviewedDamage?.GetValueOrDefault(c, effect.Damage)
                        ?? effect.Damage)) return (candidate: c, score: -100_000.0);
                if (OwnSourceSacrificeTargets.Removes(ctx, request, c, effect, aim))
                {
                    var removed = Score(c, self, new TargetEffect(TargetPolarity.Harmful), threat);
                    return (candidate: c, score: attachment is null ? removed
                        : StaticBearerPolicy.ScoreOfRemoving((Permanent)c) + Math.Clamp(removed * 0.01, -25, 25));
                }
                if (effect.SwitchesPowerAndToughness && c is Permanent switched)
                    return (candidate: c, score: SwitchPowerAndToughnessPolicy.TargetValue(ctx, switched, beforeAttacks: true)
                        + AimForecast.Points(price));
                if (combatWard) return (candidate: c, score: TargetEffect.CombatWardValue(c, self));
                if (watchedLand) return (candidate: c, score: StateChangeTargets.LandAuraScore(c, self, weights.Value));
                var aimed = effect;
                if (request.PreviewedDamage is { } forecast)
                {
                    var damage = forecast.GetValueOrDefault(c, request.FixedDamageForecast ?? effect.Damage);
                    if (damage == 0) return (candidate: c, score: double.MinValue);
                    aimed = effect with { Polarity = TargetPolarity.Harmful, Damage = damage };
                }
                var score = Score(c, self, aimed, threat) + CastJudge.CastTargetReward(helpfulCast, self, request, c)
                    + AimForecast.Points(price);
                if (c is Permanent permanent) score += DepartureWatchValue.RemovalPoints(permanent, self, aimed);
                if (effect.Returns is { } returns) score = ReturnScore(ctx, self, c, returns, score);
                if (effect.Polarity == TargetPolarity.Beneficial && score < 0
                    && OpponentThreat.LentToAnAttack(ctx, self, c, weights) is { } lent)
                    score = lent;
                var candidateChange = observed?.ForCandidate(c);
                if (effect.Polarity == TargetPolarity.Unknown
                    && (candidateChange is { } known
                        ? TurnChangePolicy.WorthOfATrade(known.Change, c, self)
                        : TurnChangePolicy.WorthOfATrade(request.Effect, c, self)) is { } trade)
                    score = trade;
                if (CopyActivationPolicy.WorthOfACopy(request.Effect, c, ctx) is { } copy) score = copy;
                if (candidateChange is { } seen ? TurnChangePolicy.WeakensAnEnemyInCombat(seen.Change, c, self)
                    : TurnChangePolicy.WeakensAnEnemyInCombat(request.Effect, c, self)) score += 1000;
                if (TurnChangePolicy.ServesNow(request, c, ctx, candidateChange)) score += 1000;
                if (attachment is not null)
                    score = attachment.Score(c) + Math.Clamp(score * 0.01, -25, 25);
                if (graveyardReturn is { } back)
                    score = GraveyardReturnPolicy.TargetValue(back, c, self);
                return (candidate: c, score);
            })
            .OrderByDescending(s => s.score)
            .ThenBy(s => TargetPriceChoice.ManaFor(request, s.candidate))
            // A count that must be filled takes the least of the bot's own (CR 601.2c), a tapped one first.
            .ThenBy(s => request.MinTargets > 1 && s.score == -100 && s.candidate is Permanent own
                ? SacrificeTradePolicy.GiveUpValue(own) * 2 - (own.IsTapped ? 1 : 0) : 0)
            // Lands score alike: a harm takes the one that gives more mana, as the choice of the mode counted on.
            .ThenByDescending(s => effect.Polarity == TargetPolarity.Harmful && s.score != -100 && s.candidate is Permanent land
                ? ModeJudge.ExtraMana(land) : 0)
            .ToList();

        // When the effect is known, an optional target is taken only if it
        // does something good: no "up to" pump on the opponent's creature.
        // Nor is an optional target of a removal effect taken on the bot's own
        // side (#4145: Yawgmoth's -1/-1 counter with no opposing creature;
        // the bot itself, for Priest of Forgotten Gods).
        var chosen = scored.Take(request.MaxTargets)
            .Where((s, i) => i < request.MinTargets
                || (effect.Polarity == TargetPolarity.Unknown && !effect.SwitchesPowerAndToughness
                    && !(request.Intent == BotIntent.Removal && (s.score < 0 || ReferenceEquals(s.candidate, self))))
                || s.score > 0)
            .Select(s => s.candidate)
            .ToList();
        // Nothing under threat and no entry to use again: one that is locked down is still worth returning (CR 400.7).
        if (delayed && chosen.Count == 0 && OptionalOtherPermanentTargetPolicy.Pick(ctx, request) is { } locked) chosen.AddRange(locked);

        EmitDecision(ctx, self, request, chosen, scored, sink);
        return chosen;
    }

    internal static IReadOnlyList<object> PickNewTargets(
        GameContext ctx, Player self, TargetRequest request, SpellCopyRetarget copy, IBotDecisionSink? sink)
    {
        var threat = Threat(ctx, self);
        var picks = SpellCopyPolicy.Retarget(ctx, self, request, copy,
            (target, effect) => effect.SwitchesPowerAndToughness && target is Permanent switched
                ? SwitchPowerAndToughnessPolicy.TargetValue(ctx, switched, beforeAttacks: true)
                : Score(target, self, effect, threat), out var scored);
        if (picks.Count > 0) EmitDecision(ctx, self, request, picks, scored, sink);
        return picks;
    }

    private static void EmitDecision(
        GameContext ctx, Player self, TargetRequest request,
        IReadOnlyList<object> chosen,
        IReadOnlyList<(object candidate, double score)> scored,
        IBotDecisionSink? sink)
    {
        if (sink is null || ReferenceEquals(sink, NullBotDecisionSink.Instance)) return;

        var chosenLabel = $"Target:{{{string.Join(",", chosen.Select(LabelCandidate))}}}";
        // Score the chosen set = sum of picked scores (mirrors how Pick picks top-N).
        var chosenSet = new HashSet<object>(chosen, ReferenceEqualityComparer.Instance);
        var chosenScore = scored.Where(s => chosenSet.Contains(s.candidate)).Sum(s => s.score);

        var alts = scored
            .Where(s => !chosenSet.Contains(s.candidate))
            .Take(3)
            .Select(s => new BotDecisionAlternative(LabelCandidate(s.candidate), s.score))
            .ToList();

        var ctxFlags = new Dictionary<string, string>
        {
            ["turn"] = ctx.TurnNumber.ToString(),
            ["phase"] = ctx.CurrentPhase?.ToString() ?? "null",
            ["candidateCount"] = scored.Count.ToString(),
            ["minTargets"] = request.MinTargets.ToString(),
            ["maxTargets"] = request.MaxTargets.ToString(),
            ["intent"] = request.Intent.ToString(),
        };
        if (!string.IsNullOrEmpty(request.Description))
            ctxFlags["request"] = request.Description;
        if (scored.Count == 1) ctxFlags["forced"] = "true";

        try
        {
            sink.Record(new BotDecision(
                DecisionType: "Target",
                Chosen: chosenLabel,
                ChosenScore: chosenScore,
                Alternatives: alts,
                Context: ctxFlags));
        }
        catch { /* observer fault must not abort engine */ }
    }

    /// <summary>
    /// Engine-side default picks for a required-target request whose candidate
    /// pool is empty (no binder-side gathering pass). Mirrors
    /// <see cref="Majik.Core.Players.Agents.HeuristicBotAgent"/>'s
    /// empty-candidate fallback: damage/removal labels aim at the opponent
    /// (face, biggest creature, most expensive permanent); "spell" labels take
    /// the top of the stack. Returns however many picks could be synthesized —
    /// when the board offers nothing (e.g. "target creature" on an empty
    /// board) the under-filled pick correctly makes the cast illegal
    /// (CR 601.2c) and the engine skips it.
    /// </summary>
    private static IReadOnlyList<object> SynthesizeDefaults(
        GameContext ctx, Player self, TargetRequest request)
    {
        var label = request.Description?.ToLowerInvariant() ?? string.Empty;
        // The biggest threat first: the player named, then whose permanent.
        var opponents = OpponentThreat.Rank(ctx, self).Select(r => r.Opponent).ToList();
        object? Opponent() => opponents.Cast<object>()
            .Where(p => request.LegalCandidates.Count == 0 || request.LegalCandidates.Contains(p))
            .FirstOrDefault() ?? OpponentThreat.Top(ctx, self);

        var picked = new List<object>();
        for (var i = 0; i < request.MinTargets; i++)
        {
            object? choice = label switch
            {
                _ when label.Contains("player") || label.Contains("any target")
                    => Opponent(),
                _ when label.Contains("creature")
                    => opponents.SelectMany(o => o.Zones.Battlefield.GetCards().OfType<Creature>()
                            .OrderByDescending(c => c.CombatDamagePower() * 10 + c.Toughness))
                        .FirstOrDefault(),
                _ when label.Contains("permanent")
                    => opponents.SelectMany(o => o.Zones.Battlefield.GetCards()
                            .OrderByDescending(ManaValue))
                        .FirstOrDefault(),
                _ when label.Contains("spell")
                    // #4299 / CR 701.5b: not an uncounterable spell while a counterable opposing one is there.
                    // Nor the bot's own spell while an opposing one is there (a second
                    // counterspell cast in response to its first would counter that one).
                    => ctx.Stack.Top is Majik.Core.Spells.ISpell top && !Majik.Core.Players.Agents.TargetPoolDefaults.IsCounterable(top)
                        || ReferenceEquals(ctx.Stack.Top?.Controller, self)
                        ? ctx.Stack.GetAll().LastOrDefault(o => !ReferenceEquals(o.Controller, self)
                            && Majik.Core.Players.Agents.TargetPoolDefaults.IsCounterable(o)) ?? ctx.Stack.Top
                        : ctx.Stack.Top,
                _ => Opponent(),
            };
            // #3667 — only a legal target (see TargetPoolDefaults).
            choice = Majik.Core.Players.Agents.TargetPoolDefaults.WithinPool(choice, request, picked, self);
            if (choice != null) picked.Add(choice);
        }
        return picked;
    }

    private static string LabelCandidate(object c) => c switch
    {
        Creature crt => $"{crt.Name}({crt.Power}/{crt.Toughness})",
        ICard card => card.Name ?? card.GetType().Name,
        Player p => $"Player:{p.Name}",
        _ => c.GetType().Name,
    };

    /// <summary>Each opponent's share of the biggest threat at a table of three
    /// or more (<see cref="OpponentThreat.Weights"/>); null with two players,
    /// where there is nothing to weigh.</summary>
    private static IReadOnlyDictionary<Player, double>? Threat(GameContext ctx, Player self) =>
        OpponentThreat.IsTable(ctx) ? OpponentThreat.Weights(ctx, self) : null;

    /// <summary>What the candidate is worth, weighted at a table by the threat
    /// its player is: among equals the biggest threat's is taken. A player who
    /// has left is never taken (CR 800.4a).</summary>
    private static double Score(
        object candidate, Player self, TargetEffect effect, IReadOnlyDictionary<Player, double>? threat)
    {
        var score = Worth(candidate, self, effect);
        if (threat is null || ControllerOf(candidate) is not { } controller || ReferenceEquals(controller, self))
            return score;
        if (controller.HasLost) return -1000;
        if (score <= 0 || !threat.TryGetValue(controller, out var weight)) return score;
        // A player is chosen by threat alone; an object keeps its own worth first.
        return candidate is Player ? score + weight : score * (1 + weight) / 2;
    }

    // Of its own, the one that gains by it comes first. One that gains nothing is never an optional pick, and as a
    // required one the smallest is risked. Another player's scores only when they lose it, and lending them a new
    // object is still better than losing one of its own.
    private static double ReturnScore(
        GameContext ctx, Player self, object candidate, Majik.Core.Definitions.EffectDef.ExileThenReturn returns, double score) =>
        score <= 0 ? ReferenceEquals(ControllerOf(candidate), self) ? score - 100 : score
            : !ReferenceEquals(ControllerOf(candidate), self) || Search.EmptySpellRule.WorthExiling(ctx, self, candidate, returns)
            ? score + 1000
            : returns.With is null ? -score / 1000 : score;

    private static Player? ControllerOf(object candidate) =>
        (candidate is StackEntry entry ? entry.Object : candidate) switch
        {
            Player p => p,
            ICard c => c.Controller ?? c.Owner,
            IStackObject o => o.Controller,
            _ => null,
        };

    private static double Worth(object candidate, Player self, TargetEffect effect)
    {
        if (effect.Polarity != TargetPolarity.Unknown)
            return ScoreForEffect(candidate, self, effect);

        if (candidate is Creature crt)
        {
            var ownedBySelf = ReferenceEquals(crt.Controller ?? crt.Owner, self);
            return ownedBySelf ? -100 : crt.CombatDamagePower() * 10 + crt.Toughness
                + 10 * PermanentWorth.PointsPerCard * PermanentWorth.Of(crt, self);
        }
        if (candidate is Player p && !ReferenceEquals(p, self))
            return 5;
        return 0;
    }

    /// <summary>The wrong side's object is -100; the right side's is positive,
    /// or 0 when the effect would do nothing to it.</summary>
    internal static double ScoreForEffect(object candidate, Player self, TargetEffect effect)
    {
        var target = candidate is StackEntry entry ? entry.Object : candidate;
        if (effect.ExchangeWorth(target, self) is { } exchange) return exchange;
        if (effect.Borrowing is { } borrowing) return BorrowedCreaturePolicy.Worth(target, self, borrowing);
        var controller = ControllerOf(target);
        var harmful = effect.Polarity == TargetPolarity.Harmful;
        // Exiled and returned: who has it afterwards says whom that helps. A token is gone (CR 111.7).
        if (effect.Returns is { } returns && target is Permanent permanent)
        {
            var back = returns.ComesBackUnder(permanent, self);
            harmful = ReferenceEquals(controller, self) ? !back : back || permanent.IsToken;
        }
        if (ReferenceEquals(controller, self) == harmful) return -100;
        // CR 701.26a: tapping a tapped permanent does nothing, and neither does untapping an untapped one.
        if (effect.LeavesTapped is { } tapped && target is Permanent already && already.IsTapped == tapped) return 0;
        // CR 502.3: nor does holding one that stays tapped anyway.
        if (effect.Holds && target is Permanent held && RequiredTargetsPolicy.StaysTapped(held)) return 0;
        // CR 702.12b: nor does destroying an indestructible one.
        if (effect.Destroys && target is Permanent lasting)
        {
            if (CombatAbilities.HasIndestructible(lasting)) return 0;
            if (ShieldCounterValue.HasShield(lasting)) return 1;
        }

        return target switch
        {
            // Lethal damage to the opponent beats anything on the board.
            Player p when harmful && effect.Damage > 0 && p.LifeTotal <= effect.Damage => 10_000,
            Player => 5,
            // Damage the creature survives is worth less than the same to the face.
            Creature c when harmful && effect.Damage > 0
                && (CombatAbilities.HasIndestructible(c) || c.Toughness - c.Damage > effect.Damage) => 1,
            // So is a creature that lives through losing toughness.
            Creature c when harmful && effect.Shrink > 0 && c.GetEffectiveToughness() - c.MarkedDamage > effect.Shrink => 1,
            // Harm takes what it does with it, a card of that counting as PointsPerCard
            // of power; a help goes to the better attacker, which a God short of its devotion is not (CR 613.1d).
            Creature c when harmful || c.IsEffectivelyCreature() => Math.Max(1, c.CombatDamagePower() * 10 + c.Toughness
                + (harmful ? 10 * PermanentWorth.PointsPerCard * PermanentWorth.Of(c, self) : 0)),
            // CR 701.5b — countering what can't be countered does nothing.
            IStackObject o when effect.Counters && !TargetPoolDefaults.IsCounterable(o) => 0,
            ISpell s => 10 + ManaValue(s.Card),
            ICard c => 1 + ManaValue(c),
            // An ability on the stack.
            IStackObject => 10,
            _ => 0,
        };
    }

    private static int ManaValue(ICard card) => ManaCost.Parse(card.ManaCost ?? "").TotalValue;
}
