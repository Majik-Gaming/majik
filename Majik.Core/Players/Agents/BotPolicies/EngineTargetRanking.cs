using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Dungeons;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>The engine bot's candidate ranking after the target rules pass.</summary>
internal static class EngineTargetRanking
{
    internal static IReadOnlyList<object> Pick(GameContext ctx, TargetRequest request, Diagnostics.VanillaShellTracker? vanillaTracker)
    {
        var label = (request.Description ?? "").ToLowerInvariant();
        var opponent = OpponentThreat.Top(ctx, ctx.Self);
        // Prefer self-side targets when the request's BotIntent flags a
        // self-favoring effect (Buff/Heal/Protection/Draw/Cantrip). Fall back
        // to the legacy label-sniff when no intent was stamped (e.g. older
        // templates or compiled rows from pre-classifier DBs).
        var preferSelf = request.Intent.HasAny(
                             BotIntent.Buff | BotIntent.Heal
                             | BotIntent.Protection | BotIntent.Draw
                             | BotIntent.Cantrip | BotIntent.BenefitsTarget)
                         || (request.Intent == BotIntent.None && LabelIsBuff(label));

        // CR 601.2c: a spell may harm one target and help its caster or another target beside it. What the instruction does
        // to this slot decides its side, not what the whole spell is for.
        var (instruction, slot) = TargetEffect.InstructionOf(request.Effect ?? EffectBeingCast(ctx), request, request.RequirementIndex);
        if ((instruction is Definitions.EffectDef.WhereX counted ? counted.Then : instruction) is Definitions.EffectDef.Sequence steps
            && TargetEffect.OfSlot(steps, slot) is { Polarity: not TargetPolarity.Unknown } said)
            preferSelf = said.Polarity == TargetPolarity.Beneficial;

        // CR 701.26b: an untap helps whoever controls its target, and does nothing to a permanent that is untapped.
        var slotEffect = TargetEffect.OfSlot(instruction, slot);
        var switches = slotEffect is { SwitchesPowerAndToughness: true };
        var untaps = slotEffect is { Polarity: TargetPolarity.Beneficial, LeavesTapped: false };
        preferSelf |= untaps;
        // CR 704.5b: a draw that empties the bot's own library and asks for more is a loss, so another player takes it.
        if (preferSelf && PairedDrawPolicy.DecksTarget(instruction, slot, ctx.Self)) preferSelf = false;
        if (request is DungeonTargetRequest)
            preferSelf = TargetEffect.OfRequest(ctx, ctx.Self, request).Polarity == TargetPolarity.Beneficial;

        // CR 303.4a: an Aura helps or harms what it will enchant, read as both bots read it.
        if (ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, ctx.Self))?.Card is { } aura
            && CurrentCharacteristics.HasType(aura, CardType.Enchantment) && CurrentCharacteristics.HasSubtype(aura, CardSubtype.Aura))
        {
            if (WatchedDamageTargets.DefensiveLifeHost(aura, ctx.Self, request) is { } host) return [host];
            var polarity = TargetEffect.OfSpell(aura, request, request.RequirementIndex, request.RequirementCount).Polarity;
            preferSelf = request.Description is "target player" or "target opponent"
                ? polarity == TargetPolarity.Beneficial : polarity != TargetPolarity.Harmful;
        }

        // Engine-supplied candidate list takes precedence. Rank them so the
        // "first N" pick is actually the most-impactful N, not the first N
        // by insertion order. Buff-style effects (label hints like "you
        // control", "you may", or no-opponent-context) flip the ranking to
        // prefer caster-side targets.
        // An Aura or Equipment whose bonus asks about its bearer is judged on each candidate, whoever gathered the pool.
        var attachment = StaticBearerPolicy.For(ctx, request);
        var watchedLand = StateChangeTargets.IsLandAura(ctx, request);
        if (request.LegalCandidates.Count > 0 && (!request.CandidatesSynthesized || attachment is not null
            || watchedLand || request.PreviewedDamage is not null || switches
            || TargetEffect.IsCombatWardCast(ctx, request)))
        {
            // Vanilla-shell graceful degrade: notice any unimplemented card
            // in the candidate pool so the operator hears about it. We still
            // rank + pick normally — for permanents the body / mana value
            // is enough signal even when the printed rules text is opaque.
            if (vanillaTracker is not null)
            {
                foreach (var candidate in request.LegalCandidates)
                {
                    if (candidate is ICard c && c.IsVanillaShell)
                    {
                        vanillaTracker.Notice(c, ctx.Self, "target candidate");
                    }
                }
            }
            if (GraveyardReturnPolicy.ForTarget(request) is { } back)
                return request.LegalCandidates
                    .Select(c => (Card: c, Value: GraveyardReturnPolicy.TargetValue(back, c, ctx.Self)))
                    .OrderByDescending(c => c.Value).Take(request.MaxTargets)
                    .Where((c, i) => i < request.MinTargets || c.Value > 0).Select(c => c.Card).ToList();
            var ordered = RankCandidates(request.LegalCandidates, ctx, opponent, preferSelf, label, request.Intent, request.Effect, request, attachment);
            if (switches)
                return ordered.Take(request.MaxTargets).Where((candidate, index) => index < request.MinTargets
                    || candidate is Permanent permanent && SwitchPowerAndToughnessPolicy.TargetValue(ctx, permanent, beforeAttacks: true) > 0)
                    .ToList();
            if (watchedLand)
            {
                var weights = OpponentThreat.Weights(ctx, ctx.Self);
                ordered = ordered.OrderByDescending(c => StateChangeTargets.LandAuraScore(c, ctx.Self, weights));
            }
            if (untaps)
                ordered = ordered.OrderByDescending(c => c is Permanent { IsTapped: true } own && ReferenceEquals(own.Controller, ctx.Self));
            // CR 701.26a: a tap does nothing to a tapped permanent.
            if (instruction is Definitions.EffectDef.Tap { Who: Definitions.Affected.Target })
                ordered = ordered.OrderByDescending(c => c is Permanent aim && SingleTapActivation.Changes(ctx, aim));
            return TargetChoice.ForRanked(ctx, request, ordered)
                ?? SeveralTargets(ordered, request, ctx) ?? ordered.Take(request.MinTargets).ToList();
        }

        // Empty candidate list — fall back to engine-side picks. Card
        // binders that lack a candidate-gathering pass (e.g. damage-any
        // templates) get sensible defaults so the cast doesn't crash.
        var picked = new List<object>();
        for (var i = 0; i < request.MinTargets; i++)
        {
            object? choice = label switch
            {
                _ when label.Contains("player") || label.Contains("any target")
                    => PickPlayerTarget(ctx, opponent, preferSelf),
                _ when label.Contains("creature")
                    => PickCreatureTarget(ctx, preferSelf),
                _ when label.Contains("permanent")
                    => PickPermanentTarget(ctx, preferSelf),
                _ when label.Contains("spell")
                    => ctx.Stack.Top,
                // A help for a land or another kind of permanent takes the bot's own (CR 303.4a).
                _ when preferSelf && request.LegalCandidates.FirstOrDefault(c => !picked.Contains(c)
                        && c is Permanent { IsPresentOnBattlefield: true } own && ReferenceEquals(own.Controller, ctx.Self)) is { } mine
                    => mine,
                _ => opponent,
            };
            // #3667 — only a legal target: the top of the stack is not a
            // spell when it is an ability, and a "mana value 2" rider is not
            // in the label sniff.
            choice = TargetPoolDefaults.WithinPool(choice, request, picked, ctx.Self);
            if (choice != null) picked.Add(choice);
        }
        return picked;
    }

    internal static IReadOnlyList<object> Retarget(GameContext ctx, TargetRequest request, SpellCopyRetarget copy)
    {
        var foe = OpponentThreat.Top(ctx, ctx.Self);
        return SpellCopyPolicy.Retarget(ctx, ctx.Self, request, copy,
            (target, effect) =>
            {
                if (!AimedByXPolicy.Worthwhile(target, request, effect, request.Effect, ctx)) return 0;
                if (effect.SwitchesPowerAndToughness && target is Permanent switched)
                    return SwitchPowerAndToughnessPolicy.TargetValue(ctx, switched, beforeAttacks: true);
                return Score(target, ctx.Self, foe, effect.Polarity == TargetPolarity.Beneficial,
                    request.Description, request.Intent);
            }, out _);
    }

    /// <summary>
    /// The picks of a slot of several permanents whose effect says whether it helps (CR 601.2c): every one of the bot's own
    /// for a help, every opponent's that the change does something to for a harm, then only what the minimum forces. Null for
    /// any other request. One pass over the ranked candidates: no subset is searched.
    /// </summary>
    private static IReadOnlyList<object>? SeveralTargets(IEnumerable<object> ordered, TargetRequest request, GameContext ctx)
    {
        var self = ctx.Self;
        if (request.MaxTargets < (request.HasBoundCeiling ? 1 : 2)
            || (request.Effect ?? EffectBeingCast(ctx)) is not { } effect) return null;
        // A change until end of turn is read from its numbers, one with keywords and numbers among them; a trade of
        // toughness for power is neither a help nor a harm and is left to the ranking.
        var turn = CardText.Families.TurnChangeRows.Of(effect);
        if (turn is { Power: > 0, Toughness: < 0 }) return null;
        var change = RequiredTargetsPolicy.ChangeTo(effect, request.RequirementIndex)
            ?? (effect is Definitions.EffectDef.RestrictCombat { Who: Definitions.Affected.Target named } combat
                && named.Slot == request.RequirementIndex ? combat.DescribePaymentBenefit() : null);
        if ((turn is null ? change?.Helps : turn.Toughness >= 0 && turn.Power >= 0) is not { } helps) return null;
        var ranked = ordered.ToList();
        var wanted = ranked.Where(c => c is Permanent p && (helps
                ? p.Controller == self
                : p.Controller != self && self.Game?.AreOpponents(self.Id, p.Controller!.Id) != false)
                && (change is not { } does || RequiredTargetsPolicy.Touches(does, p)))
            .Take(request.MaxTargets).ToList();
        if (wanted.Count < request.MinTargets)
            // A harm fills its count with other players' first, then with what it does nothing to (a tapped one for "tap").
            wanted.AddRange(ranked.Except(wanted)
                .OrderBy(c => helps || c is not Permanent { Controller: { } controller } p || controller != self ? 0
                    : change is { } harm && !RequiredTargetsPolicy.Touches(harm, p) ? 1 : 2)
                .Take(request.MinTargets - wanted.Count));
        return wanted;
    }

    // A spell's request carries no effect: its definition does. A mode's targets are the mode's own (CR 700.2c).
    private static Definitions.EffectDef? EffectBeingCast(GameContext ctx) =>
        ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, ctx.Self)) is { } cast
            && ctx.SpellDefinitions?.Invoke(cast.Card, ctx.Self)?.AsAnnounced(cast.Additional, cast.Alternative) is { Modes.Count: 0 } definition
            ? definition.Effect : null;

    /// <summary>Heuristic: rank candidates so high-impact picks come first.
    /// Removal/burn defaults to opponent's biggest threat. Buff defaults to
    /// caster's best attacker. Players: lethal-face when opponent low, else
    /// damage opponent.</summary>
    private static IEnumerable<object> RankCandidates(
        IReadOnlyList<object> candidates, GameContext ctx, Player? opponent,
        bool preferSelf, string label, BotIntent intent = BotIntent.None, Definitions.EffectDef? effect = null,
        TargetRequest? request = null, StaticBearerPolicy? attachment = null)
    {
        var self = ctx.Self;
        var weights = new Lazy<IReadOnlyDictionary<Player, double>>(() => OpponentThreat.Weights(ctx, self));
        var helpfulCast = CastJudge.HelpfulSpellBeingAimed(ctx, request);
        var observed = TurnChangePolicy.ObserveTarget(request, ctx);
        var aimed = request is null ? TargetEffect.Unknown : TargetEffect.OfRequest(ctx, self, request);
        var damage = request is null ? null : TargetEffect.ConditionedDamage(ctx, self, request);
        var combatWard = request is not null && TargetEffect.IsCombatWardCast(ctx, request);
        var aim = request is null ? default : new AimForecast(ctx, request);
        // Beside a creature that is sacrificed when it becomes the target, one that the damage kills counts as killed too.
        if (damage is null && aimed.Damage > 0 && request is not null
            && candidates.Any(c => OwnSourceSacrificeTargets.Removes(ctx, request, c, aimed, aim))) damage = aimed.Damage;
        return candidates.OrderByDescending(c =>
        {
            var reaches = request?.PreviewedDamage?.GetValueOrDefault(c, request.FixedDamageForecast ?? aimed.Damage)
                ?? aimed.Damage;
            var price = aim.Of(c);
            if (AimForecast.Ruins(ctx, c, price, reaches)) return -100_000;
            if (request?.PreviewedDamage?.ContainsKey(c) == true && reaches == 0
                && !OwnSourceSacrificeTargets.Removes(ctx, request, c, aimed, aim)) return double.MinValue;
            if (c is Player player && ContextOpponents.AreOpposed(self, player)
                && OpponentThreat.TakesTheLastLife(player, reaches)) return 10_000;
            if (attachment is not null)
                return (OwnSourceSacrificeTargets.Removes(ctx, request!, c, aimed, aim) ? StaticBearerPolicy.ScoreOfRemoving((Permanent)c) : attachment.Score(c))
                    + Math.Clamp(Score(c, self, opponent, preferSelf, label, intent) * 0.01, -25, 25);
            if (aimed.SwitchesPowerAndToughness && c is Permanent switched)
                return SwitchPowerAndToughnessPolicy.TargetValue(ctx, switched, beforeAttacks: true) + AimForecast.Points(price);
            if (combatWard) return TargetEffect.CombatWardValue(c, self);
            var candidateChange = observed?.ForCandidate(c);
            if ((candidateChange is { } known ? TurnChangePolicy.WorthOfATrade(known.Change, c, self)
                : TurnChangePolicy.WorthOfATrade(effect, c, self)) is { } trade) return trade;
            if (CopyActivationPolicy.WorthOfACopy(effect, c, ctx) is { } copy) return copy;
            double score = Score(c, self, opponent, preferSelf, label, intent)
                + CastJudge.CastTargetReward(helpfulCast, self, request, c) + AimForecast.Points(price);
            if (c is Permanent permanent) score += DepartureWatchValue.RemovalPoints(permanent, self, aimed);
            if (request is not null && OwnSourceSacrificeTargets.Removes(ctx, request, c, aimed, aim))
                return (aimed.Damage > 0 ? 1000 : 0) + Score(c, self, opponent, false, label, intent);
            var aimedDamage = request?.PreviewedDamage is null ? damage : reaches;
            if (aimedDamage is > 0 && c is Permanent { Controller: { } controller } target
                && controller != self && self.Game?.AreOpponents(self.Id, controller.Id) != false
                && (target.IsEffectivelyCreature() && !CombatAbilities.HasIndestructible(target)
                        && aimedDamage >= target.GetEffectiveToughness() - target.MarkedDamage
                    || CurrentCharacteristics.HasType(target, CardType.Planeswalker) && aimedDamage >= target.GetEffectiveLoyalty()))
                score += 1000;
            if (candidateChange is { } seen ? TurnChangePolicy.WeakensAnEnemyInCombat(seen.Change, c, self)
                : TurnChangePolicy.WeakensAnEnemyInCombat(effect, c, self)) return score + 1000;
            if (request is not null && TurnChangePolicy.ServesNow(request, c, ctx, candidateChange)) return score + 1000;
            return preferSelf && score < 0 && OpponentThreat.LentToAnAttack(ctx, self, c, weights) is { } lent ? lent : score;
        })
        .ThenBy(c => TargetPriceChoice.ManaFor(request, c))
        // Lands and tokens have mana value 0 (CR 202.3a), so both sides' score alike: a removal takes an opponent's.
        .ThenByDescending(c => !preferSelf && intent.HasAny(BotIntent.Removal) && !ReferenceEquals(self, c switch
        {
            ICard card => card.Controller,
            Player player => player,
            _ => null,
        }))
        .ThenByDescending(c => !preferSelf && c is Permanent land ? ModeJudge.ExtraMana(land) : 0);
    }

    private static int Score(object candidate, Player self, Player? opponent, bool preferSelf, string label, BotIntent intent = BotIntent.None)
    {
        switch (candidate)
        {
            case Player p:
                if (preferSelf)
                {
                    // Self-favoring effect (Heal, Draw-to-target-player, etc.) —
                    // self beats opponent regardless of life total.
                    return ReferenceEquals(p, self) ? 1000 : 0;
                }
                // Adversarial effect (Burn/Removal-on-player) — pick the
                // closest-to-lethal opponent. Lower life = higher score.
                // At a table the biggest threat that is offered: it first, then
                // the others still in the game ahead of the bot itself.
                if (ReferenceEquals(p, opponent)) return 1000 - p.LifeTotal;
                if (ReferenceEquals(p, self) || p.HasLost) return 0;
                return (int)Math.Min(500, OpponentThreat.Score(self, p) / 4);

            case Permanent c when c.IsEffectivelyCreature():
                var bigThreat = c.CombatDamagePower() * 10 + c.GetEffectiveToughness();
                if (Majik.Core.Combat.CombatAbilities.HasFlying(c)) bigThreat += 5;
                if (Majik.Core.Combat.CombatAbilities.HasTrample(c)) bigThreat += 5;
                if (Majik.Core.Combat.CombatAbilities.HasLifelink(c)) bigThreat += 8;
                if (Majik.Core.Combat.CombatAbilities.HasDeathtouch(c)) bigThreat += 3;
                // Intent-aware bumps. Removal+Burn weight combat damage more heavily so
                // the biggest opposing threat ranks highest. Pump+CombatTrick
                // prefer our attackers' damage over flat board stats.
                if (intent.HasAny(BotIntent.Removal | BotIntent.Burn))
                {
                    bigThreat += c.CombatDamagePower() * 5;                         // emphasise damage
                }
                if (intent.HasAny(BotIntent.Buff | BotIntent.CombatTrick))
                {
                    bigThreat += c.CombatDamagePower() * 3;                         // bias toward existing attackers
                }
                // For removal: opponent's biggest is BEST; ours is WORST.
                // For buff: ours is BEST; opponent's is WORST.
                var ownership = ReferenceEquals(c.Controller, self) ? 1 : -1;
                return preferSelf ? bigThreat * ownership : bigThreat * -ownership;

            // Counter an opposing entry that the effect can remove. Rank spells by their printed cost.
            case IStackObject entry when intent.HasAny(BotIntent.Counter):
                if (!TargetPoolDefaults.IsCounterable(entry)) return 0;
                if (ReferenceEquals(entry.Controller, self)) return -100;
                var spellCmc = entry is ISpell { Card: { } source } ? ManaCost.Parse(source.ManaCost ?? "").TotalValue : 0;
                return 100 + spellCmc * 10;

            case Cards.ICard card:
                // Generic non-creature permanent / card target. Score by
                // mana value as a "spend" proxy — bigger mana value = more
                // valuable target. Ownership flip same as creature.
                var cmc = ValueObjects.ManaCost.Parse(card.ManaCost ?? "").TotalValue;
                // Bounce / Discard / Mill: opponent's most-expensive card is best.
                if (intent.HasAny(BotIntent.Bounce | BotIntent.Discard | BotIntent.Mill))
                {
                    var oppOwned = ReferenceEquals(card.Controller, self) ? -1 : 1;
                    // A land has mana value 0 (CR 202.3a): the side still decides.
                    return (cmc * 5 + 1) * oppOwned;
                }
                var own = ReferenceEquals(card.Controller, self) ? 1 : -1;
                return preferSelf ? cmc * own : cmc * -own;

            default:
                return 0;
        }
    }

    private static bool LabelIsBuff(string label) =>
        label.Contains("you control")
        || label.Contains(" yours")
        || label.Contains("gains")
        || label.Contains("gain life")
        || label.Contains("draws")
        || label.Contains("you own");

    private static object? PickPlayerTarget(GameContext ctx, Player? opponent, bool preferSelf)
        => preferSelf ? (object?)ctx.Self : opponent;

    // The biggest threat's permanent first; the next opponent's when it has none.
    private static IEnumerable<Player> TargetSide(GameContext ctx, bool preferSelf) =>
        preferSelf ? [ctx.Self] : OpponentThreat.Rank(ctx, ctx.Self).Select(r => r.Opponent);

    private static object? PickCreatureTarget(GameContext ctx, bool preferSelf) =>
        TargetSide(ctx, preferSelf)
            .SelectMany(p => p.Zones.Battlefield.GetCards().Creatures()
                .OrderByDescending(c => c.CombatDamagePower() * 10 + c.GetEffectiveToughness()))
            .FirstOrDefault();

    private static object? PickPermanentTarget(GameContext ctx, bool preferSelf) =>
        TargetSide(ctx, preferSelf)
            .SelectMany(p => p.Zones.Battlefield.GetCards()
                .OrderByDescending(c => ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue))
            .FirstOrDefault();

}
