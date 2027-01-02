using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for a harm that must have its targets ("destroy six target creatures", CR 601.2c): with too few
/// permanents of opponents to name, the rest of the count is the bot's own. It is worth it only when what opponents lose is
/// worth more than what the bot has to add. A permanent the harm does nothing to (an indestructible one for "destroy", CR
/// 702.12b; a tapped one for "tap") fills the count at no cost and is no gain. Not a rule of the game: the cast stays legal,
/// only the bot does not propose it. An "up to" count has nothing to fill, so a spell that is only such a harm waits until there
/// is something to take. Words that name only the bot's own ("two target lands you control") leave no choice and are left alone.
/// </summary>
public static class RequiredTargetsPolicy
{
    /// <summary>Whether a spell of <paramref name="definition"/> is worth casting for the targets there are now. One this
    /// policy does not judge (modal, a rider that helps the target) returns true. <paramref name="atLeast"/>: the smallest
    /// count judged here; the client's bot judges a single target by its own rule.</summary>
    public static bool WorthCasting(SpellDefinition definition, ICard card, Player self, GameContext ctx, int atLeast = 1)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(ctx);
        return definition.Modes.Count > 0 || WorthCasting(definition.Effect, definition.TargetRequests, card, self, ctx, atLeast);
    }

    /// <summary>The same of one effect with its own target requests: a whole spell, or one mode of a modal one.</summary>
    internal static bool WorthCasting(EffectDef? effect, IReadOnlyList<TargetRequest> requests, ICard card, Player self,
        GameContext ctx, int atLeast = 1) =>
        effect is null || Worth(effect, requests.Count, slot => requests[slot].Spec, atLeast,
            new TargetChooser(self, card, SourceIsSpell: true), ctx);

    /// <summary>The same for an activation that must have several targets. One target is judged by the policy of what the
    /// ability does (<see cref="TargetedRemovalActivationPolicy"/>, <see cref="ReturnToHandActivationPolicy"/>), and a cost
    /// that sacrifices a chosen permanent by <see cref="CreatureSacrificeActivationPolicy"/>. A cycling
    /// ability is judged by the trigger its cost sets off.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        // CR 702.29c, 603.3d: the trigger of a paid cycling cost must have its targets too.
        if (TriggerDef.SelfCycles.RequiredBy(ability) is { } cycled)
            return Worth(cycled.Effect, cycled.Targets.Count, slot => cycled.Targets[slot], atLeast: 2,
                new TargetChooser(ctx.Self, (ICard)ability.Source), ctx, sorcery: true);
        // InstructionWorth scores these targets together with the change of control and its costs.
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Targets: [_], Effect: var effect } }
            && BorrowedCreaturePolicy.ControlOf(effect)?.TargetSlot is 0) return true;
        if (PairedDrawPolicy.Worth(ability, ctx) is { } pairedDraw) return pairedDraw;
        if (NamedCounterTargetPolicy.Worth(ability, ctx) is { } worth) return worth;
        if (ability is ActivatedAbility activation && EndStepActivationWorth.Best(activation, ctx) is { } endStep)
            return endStep.Value > 0;
        return ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: ICard source }
            || ability.Costs.OfType<ISacrificeChoiceCost>().Any()
            || Worth(frame.Effect, frame.Targets.Count, slot => frame.Targets[slot], atLeast: 2,
                new TargetChooser(ctx.Self, source), ctx, frame.Timing.SorcerySpeed);
    }

    private static bool Worth(EffectDef effect, int slots, Func<int, TargetSpec> spec, int atLeast, TargetChooser chooser,
        GameContext ctx, bool sorcery = false)
    {
        if (slots == 2 && effect is EffectDef.Instructions independent
            && JoinedTargetWorth.Value(independent, spec, ctx, chooser, sorcery: sorcery) is { } joined) return joined.Value > 0;
        if (slots == 1 && effect is EffectDef.Instructions steps)
        {
            var target = spec(0);
            var valuesTogether = InstructionWorth.JudgesBoundTarget(steps);
            // Judge what the spell does to its required target apart from what it does for the caster (CR 601.2c, 608.2c).
            var direction = chooser.SourceIsSpell && target is { Min: 1, Max: 1, Filter: ZoneSelector }
                && steps.Steps.Any(InstructionWorth.HasIndependentPayoff) ? TargetEffect.OfSlot(steps, 0)?.Polarity : null;
            if (direction is TargetPolarity.Beneficial or TargetPolarity.Harmful)
            {
                var candidates = TargetEvaluator.Candidates(target, ctx, chooser).Where(candidate =>
                    candidate is not Permanent permanent || ContextOpponents.AreOpposed(ctx.Self, permanent.Controller)
                        == (direction == TargetPolarity.Harmful));
                if (valuesTogether) return InstructionWorth.BoundTargetHasValue(steps, ctx, candidates, optional: false);
                if (!candidates.Any()) return false;
            }
            if (valuesTogether)
                return InstructionWorth.BoundTargetHasValue(steps, ctx, TargetEvaluator.Candidates(target, ctx, chooser),
                    target.Min == 0);
        }
        if (DoubleCountersPolicy.Worth(effect, spec, chooser, ctx) is { } doubled) return doubled;
        // The exact X and the value of each exchange are judged together by AimedByXPolicy.
        if (effect is EffectDef.TokensForExiledCreatures) return true;
        if (TokenCopyPolicy.Judges(effect) && TokenCopyPolicy.Worth(effect, ctx, slots, spec, chooser) is { } copies)
            return copies > 0;
        // CR 701.14a: what a fight does to each of its two targets depends on the other.
        if (effect is EffectDef.Fight fight) return FightPolicy.HasGoodPair(fight, spec, chooser, ctx);
        if (slots == 1 && TargetTokenBatchWorth.Worth(effect, spec(0), chooser, ctx) is { } tokenBatch)
            return tokenBatch;
        if (effect is EffectDef.ThenForTargetController rider && (uint)rider.Slot < (uint)slots
            && LifeGainRiderPolicy.HasWinningTarget(effect, rider.Slot, spec(rider.Slot), chooser, ctx)) return true;
        if (effect is EffectDef.ThenForTargetController loss && (uint)loss.Slot < (uint)slots
            && LifeLossRiderPolicy.Worth(effect, loss.Slot, spec(loss.Slot), chooser, ctx) is { } settled) return settled;
        if (effect is EffectDef.GainLife { Who: Drawers.Target gainTarget, Amount: QuantityDef.Fixed amount }
            && (uint)gainTarget.Slot < (uint)slots)
            return TargetEvaluator.Candidates(spec(gainTarget.Slot), ctx, chooser).OfType<Player>()
                .Any(player => LifeGainRiderPolicy.Worth(ctx.Self, player, amount.Value) > 0);
        var changes = Changes(effect);
        foreach (var change in changes)
        {
            if (change.Helps || change.Who is not Affected.Target { JoinedSource: null, Slot: var slot } || slot >= slots) continue;
            if (IsTapBesideDividedDamage(effect, slot)) continue;
            // A slot that is also helped is a trade of its own.
            if (changes.Exists(other => other.Helps && other.Who is Affected.Target helped && helped.Slot == slot)) continue;
            var target = spec(slot);
            // An ability that only holds a permanent has no policy of its own: one target is judged here.
            var judged = target.Min >= (change.Holds || change.OffersControllerAFreeSpell ? 1 : atLeast) || target.Min == 0 && atLeast == 1 && effect is not EffectDef.Sequence;
            if (judged && !WorthNaming(change, target, chooser, ctx)) return false;
        }
        return true;
    }

    /// <summary>Whether <paramref name="slot"/> is only tapped by a spell that also divides damage (CR 608.2c). The damage is what
    /// the spell is for: with little of the others' to tap, what the tap takes of the bot's own untaps in its next turn. A spell
    /// that could tap only its own is still held (<see cref="CastJudge"/>).</summary>
    public static bool IsTapBesideDividedDamage(EffectDef? effect, int slot) =>
        effect is EffectDef.Sequence && ChangeTo(effect, slot) is { LeavesTapped: true }
        && EffectDef.DividedAmongTargets.In(effect) is EffectDef.DivideDamage;

    /// <summary>Choose a player for a paired draw or group tap, or a permanent for an announced opponent seat
    /// (CR 601.2c). These choices use the visible, legal pool.</summary>
    public static IReadOnlyList<object>? ChooseForOpponent(GameContext game, TargetRequest request)
    {
        if (request.LegalCandidates is [Player, ..])
        {
            var (instruction, slot) = TargetEffect.PlayerInstruction(game, request);
            if (PairedDrawPolicy.Pick(game, request, instruction, slot) is { } drawer) return drawer;
            if (GroupTapPolicy.ChooseTarget(game, request, instruction, slot) is { } group) return group;
        }
        if (LifeGainRiderPolicy.Pick(game, request) is { } life) return life;
        if (LifeLossRiderPolicy.Pick(game, request) is { } loss) return loss;
        if (request.LegalCandidates is [Permanent, ..] && AttackProtectionPolicy.ChooseTarget(game, request) is { } protectedAim)
            return protectedAim;
        if (request.OpponentSeat is null) return null;
        var change = request.Effect is { } effect ? ChangeTo(effect, request.PrintedSlot ?? 0) : null;
        return BestOpposingPermanent(game, request, change);
    }

    internal static IReadOnlyList<object> BestOpposingPermanent(GameContext game, TargetRequest request,
        EffectDef.RecipientChange? change, bool skipDoomed = false)
    {
        var self = game.Self;
        Permanent? best = null;
        var bestValue = 0;
        var aimed = TargetEffect.OfRequest(game, self, request);
        var aim = new BotPolicies.AimForecast(game, request);
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent permanent || (permanent.Controller ?? permanent.Owner) is not { } controller
                || self == controller || self.Game?.AreOpponents(self.Id, controller.Id) == false
                || change is { } applied && !Touches(applied, permanent)
                    && !BotPolicies.OwnSourceSacrificeTargets.Removes(game, request, permanent, aimed, aim)
                || skipDoomed && SacrificeSituation.IsDoomed(permanent)) continue;
            var value = change is { Destroys: true } && ShieldCounterValue.HasShield(permanent)
                ? 1 : SacrificeTradePolicy.GiveUpValue(permanent);
            if (value <= bestValue) continue;
            best = permanent;
            bestValue = value;
        }
        return best is not null ? [best] : [];
    }

    /// <summary>What <paramref name="effect"/> does to the target in <paramref name="slot"/>, when every step that touches it
    /// agrees whether it helps; else null.</summary>
    internal static EffectDef.RecipientChange? ChangeTo(EffectDef effect, int slot)
    {
        var changes = Changes(effect).FindAll(change => change.Who is Affected.Target target && target.Slot == slot);
        return changes.Count > 0 && changes.TrueForAll(change => change.Helps == changes[0].Helps) ? changes[0] : null;
    }

    private static List<EffectDef.RecipientChange> Changes(EffectDef effect)
    {
        var changes = new List<EffectDef.RecipientChange>();
        Collect(effect);
        return changes;

        void Collect(EffectDef step)
        {
            if (step is EffectDef.Sequence sequence)
                foreach (var each in sequence.Steps) Collect(each);
            else if (step.DescribeRecipientChange() is { } change)
                changes.Add(change);
        }
    }

    private static bool WorthNaming(EffectDef.RecipientChange change, TargetSpec target, TargetChooser chooser, GameContext ctx)
    {
        if (target is not { Filter: ZoneSelector filter, Rules: { DistinctFromRequest: null, ControlledByRequest: null } }
            || EntryReturnPolicy.OnlyYours(filter.Filter)) return true;
        var self = chooser.Controller;
        var gains = new List<int>();
        var costs = new List<int>();
        var idle = 0;
        foreach (var candidate in TargetEvaluator.Candidates(target, ctx, chooser))
        {
            if (candidate is not Permanent permanent) return true;
            var theirs = !ReferenceEquals(permanent.Controller, self)
                && self.Game?.AreOpponents(self.Id, permanent.Controller!.Id) != false;
            if (!Touches(change, permanent)) idle++;
            // CR 400.7: one that is leaving anyway loses nothing more, and a return to hand saves it.
            else if (theirs)
            {
                var gain = change.Destroys && ShieldCounterValue.HasShield(permanent)
                    ? 1 : RemovalValue(permanent, change.OffersControllerAFreeSpell);
                if (change.OffersControllerAFreeSpell && gain <= 0) idle++;
                else gains.Add(gain);
            }
            else if (!SacrificeSituation.IsDoomed(permanent)) costs.Add(SacrificeTradePolicy.GiveUpValue(permanent));
            else if (change.Returns) gains.Add(1);
            else idle++;
        }
        // Too few to announce it at all is not this policy's to say.
        if (target.Min > 0 && gains.Count + costs.Count + idle < target.Min) return true;
        if (gains.Count == 0) return false;
        var added = target.Min - gains.Count - idle;
        if (added <= 0) return true;
        costs.Sort();
        return gains.Sum() > costs.Take(added).Sum();
    }

    // The hidden part of the library is never inspected. A free cast can replace a small permanent
    // with a better one, using the same estimate for the original spell and either demonstrate copy.
    internal static int RemovalValue(Permanent permanent, bool offersFreeSpell)
    {
        const int freeSpellValue = 6;
        var gain = SacrificeTradePolicy.GiveUpValue(permanent);
        return offersFreeSpell && permanent.Controller is { Zones.Library.Count: > 0 } ? gain - freeSpellValue : gain;
    }

    /// <summary>Whether the change does anything to <paramref name="permanent"/> now.</summary>
    internal static bool Touches(EffectDef.RecipientChange change, Permanent permanent) =>
        !(change.Destroys && CombatAbilities.HasIndestructible(permanent))
        && !(change.LeavesTapped is { } tapped && permanent.IsTapped == tapped)
        && !(change.Holds && StaysTapped(permanent));

    /// <summary>CR 502.3: it is tapped, and something keeps it so in its controller's next untap step already.</summary>
    public static bool StaysTapped(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        return permanent is { IsTapped: true, Controller: { } controller }
            && (UntapStepRestrictions.ShouldSkipUntap(permanent, controller)
                || controller.Game?.Services.Effects.PreventsUntapDuringStep(permanent) == true);
    }
}
