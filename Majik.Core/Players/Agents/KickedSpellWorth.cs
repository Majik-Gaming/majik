using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Simulation;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values both announced forms of a spell on the same public board (CR 601.2b–c, 702.33g).</summary>
internal static class KickedSpellWorth
{
    /// <summary>What the kicked form does more than the plain one, in cards, before anything is paid; null when an
    /// instruction has no estimate. A kicked form that does nothing here gains nothing.</summary>
    internal static double? Gain(GameContext game, ICard card, IReadOnlyList<IAdditionalCost> additional) =>
        game.SpellDefinitions?.Invoke(card, game.Self) is { Kicked: not null } printed
            ? Gain(game, card, printed, additional) : SacrificeEntryGain(game, card, KickerChoices.Of(additional));

    /// <summary>Whether the gain is worth the mana of a mana kicker. <see cref="KickerMarginalValue"/> weighs the price of
    /// every other kicker.</summary>
    internal static bool? Worth(GameContext game, ICard card, SpellDefinition printed,
        IReadOnlyList<IAdditionalCost> additional) =>
        Gain(game, card, printed, additional) is { } cards
            ? cards > additional.OfType<KickerAdditionalCost>().Sum(cost => cost.KickerCost.CheapestTotal) * 0.25 : null;

    internal static IReadOnlyList<IAdditionalCost>? Payable(ICard card, IAlternativeCost? alternative, GameContext game)
    {
        if (PrintedCastCosts.Kicker(card) is not { } payment) return null;
        var printed = game.SpellDefinitions?.Invoke(card, game.Self);
        if (printed is not { Kicked: not null } && WorthSacrificeEntry(game, card, [payment], new(1)) != true) return null;
        var way = CastOptions.Candidates(game.Self, game).FirstOrDefault(candidate =>
            candidate.Card == card && candidate.Kind == CastOptions.KickedKind && Equals(candidate.Alternative, alternative));
        if (way?.Additional is not { } costs
            || printed is { Kicked: not null }
                && (DoubleCountersPolicy.WorthKicker(printed, card, game) ?? Worth(game, card, printed, costs)) != true)
            return null;
        return new OfferDryRun(game, game.Self.Game?.Services.Effects).Offer(way)?.Additional;
    }

    private static double? Gain(GameContext game, ICard card, SpellDefinition printed,
        IReadOnlyList<IAdditionalCost> additional)
    {
        var kicked = printed.AsAnnounced(additional);
        if (printed.HasVariableX && printed.Effect is EffectDef.DealDamage { Amount: QuantityDef.X }
            && kicked.Effect is EffectDef.DealDamage { Amount: QuantityDef.Scaled { Inner: QuantityDef.X, Multiplier: > 1 } scale }
            && printed.TargetRequests is [var request])
            return DoubledDamageGain(game, card, printed, kicked, request.Spec, scale.Multiplier, additional);
        if (printed.HasVariableX || kicked.Modes.Count > 0 || printed.Effect is not { } plainEffect
            || kicked.Effect is not { } paidEffect) return null;
        if (!TargetFeasibility.HasLegalTargets(kicked, game, card)) return 0;

        var plain = Value(game, card, printed, plainEffect);
        var paid = Value(game, card, kicked, paidEffect);
        // An unwanted plain form is not cast at all, so the kicked one is measured against doing nothing.
        return plain is null || paid is null ? null : paid > 0 ? paid - Math.Max(0, plain.Value) : 0;
    }

    private static double DoubledDamageGain(GameContext game, ICard card, SpellDefinition plain,
        SpellDefinition paid, TargetSpec target, int multiplier, IReadOnlyList<IAdditionalCost> additional)
    {
        var foes = TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, card, SourceIsSpell: true))
            .OfType<Permanent>().Where(permanent => permanent.Controller is { } owner
                && ContextOpponents.AreOpposed(game.Self, owner)).ToArray();
        if (foes.Length == 0) return 0;
        return Cards(Math.Max(0, Best(paid, multiplier, additional) - Best(plain, 1, null)));

        int Best(SpellDefinition form, int scale, IReadOnlyList<IAdditionalCost>? costs)
        {
            var x = AimedByXPolicy.FindX(game, card, form, null, costs, null, static x => x > 0, highest: 10);
            if (x is null) return 0;
            return foes.Where(foe => TargetedDamageActivationPolicy.Fells(foe,
                    StandingDamageForecast.Arriving(game.Self.Replacements, foe, x.Value * scale, card), deathtouch: false))
                .Select(SacrificeTradePolicy.Value).DefaultIfEmpty().Max();
        }
    }

    internal static double? EntryGain(GameContext game, Permanent entrant, TriggeredAbilityDef frame) =>
        CastJudge.WorthEntryTrigger(game, entrant, frame, spentForIt: true)
            ? Value(game, entrant, frame.Targets, frame.Effect, sourceIsSpell: false) : 0;

    private static double? Value(GameContext game, ICard card, SpellDefinition form, EffectDef effect) =>
        Value(game, card, new Seq<TargetSpec>(form.TargetRequests.Select(request => request.Spec)), effect, sourceIsSpell: true);

    private static double? Value(GameContext game, ICard card, Seq<TargetSpec> specs, EffectDef effect, bool sourceIsSpell)
    {
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: sourceIsSpell);
        var pools = specs.Select(spec => TargetEvaluator.Candidates(spec, game, chooser)).ToList();
        if (effect is EffectDef.Conditional { Condition: ConditionDef.TargetIs test } conditional
            && (uint)test.Slot < pools.Count)
        {
            pools[test.Slot] = ConditionalTargetPolicy.Passing(game, test, pools[test.Slot]);
            if (pools[test.Slot].Count < specs[test.Slot].Min) return 0;
            effect = conditional.Then;
        }
        if (effect is EffectDef.Destroy { Who: Affected.Target aimed, OnlyWithManaValue: { Value.Printed: { } max } bound }
            && (uint)aimed.Slot < pools.Count)
            return Cards(pools[aimed.Slot].OfType<Permanent>()
                .Where(target => bound.Admits(target.GetEffectiveManaValue(), max))
                .Select(target => JoinedTargetWorth.Score(effect, game, target)).DefaultIfEmpty().Max());
        if (effect is EffectDef.Mill { Who: Drawers.Each { Group: DamagedPlayers.Opponents }, Count: QuantityDef.Fixed } mill)
            return MillWorth.ShareOfLibraries(game, mill);
        if (specs is [{ Min: 1, Max: 1 }] && TurnChangePolicy.NamedGroup(effect) is { Slot: 0 })
            return Cards(pools[0].Select(player => TurnChangePolicy.NamedGroupWorth(effect, player, game)).DefaultIfEmpty().Max());
        if (specs is [{ Min: 1, Max: 1 }] && effect is EffectDef.PhaseOut { Who: Affected.Target { Slot: 0 } })
            return Cards(pools[0].OfType<Permanent>().Select(one => PhaseOutPolicy.GroupScore(game, [one])).DefaultIfEmpty().Max());

        if (specs is [{ Min: 0 } group] && SequenceWorth.TapParagraph(effect, out var tap, out var payoff))
            return Cards(SequenceWorth.Untargeted(payoff, game, card) + pools[0].OfType<Permanent>()
                .Select(candidate => SequenceWorth.TapValue(tap, game, candidate))
                .Where(value => value > 0).OrderDescending().Take(group.Max).Sum());

        if (effect is EffectDef.Instructions joined)
        {
            if (specs.Count == 2 && JoinedTargetWorth.Value(joined, slot => specs[slot], game, chooser) is { } pair)
                return Cards(pair.Value);
            if (specs is [var target] && SequenceWorth.Supports(joined))
            {
                var alone = target.Min == 0 ? SequenceWorth.Of(joined, game, card, null) : int.MinValue;
                return Cards(pools[0].Select(candidate => SequenceWorth.Of(joined, game, card, candidate))
                    .Append(alone).Max());
            }
        }

        return Step(effect, new ModeJudge.View(game, game.Self, specs, pools, trackRemoved: false));

        double? Step(EffectDef step, ModeJudge.View view)
        {
            if (step is EffectDef.Sequence sequence) return Sum(sequence.Steps, view);

            if (JoinedTargets.Slot(step) is int slot && (uint)slot < pools.Count
                && (step.HasInstructionValue || JoinedTargetWorth.SupportsStep(step)))
            {
                var values = pools[slot].Select(candidate => TargetValue(step, candidate))
                    .OrderDescending().Take(specs[slot].Max)
                    .Where((value, index) => index < specs[slot].Min || value > 0);
                return Cards(values.Sum());
            }
            // CR 400.2: the hand is the bot's own to read.
            if (step is EffectDef.MayPutFromHand { MaximumManaValue: null, MaximumCount: null } entry)
                return HandEntryPolicy.Best(entry.Eligible(game.Self, cap: null)) is { } best
                    ? Cards(SacrificeTradePolicy.Value(best)) : 0;
            if (TurnChangeRows.Of(step) is { Who: Affected.Each })
                return Cards(JoinedTargetWorth.Project(step, game, card, null, null));
            var worth = step.ModeWorth(view);
            return worth != view.Unread ? worth : step is EffectDef.Instructions ordered ? Sum(ordered.Steps, view) : null;
        }

        // The two forms differ in where the card ends up or in how many are saved, which one target alone does not show.
        int TargetValue(EffectDef step, object candidate)
        {
            var value = JoinedTargetWorth.Score(step, game, candidate);
            if (value <= 0) return value;
            // A card returned to the battlefield is not paid for again, a point for each mana.
            if (step is EffectDef.ReturnFromGraveyard { To: ReturnTo.Battlefield } && candidate is ICard back)
                return value + SacrificeTradePolicy.CardValue(back) / 2;
            // Alone, against a form that takes the card for good: its owner still has it (CR 400.3). A token is gone (CR 111.7).
            if (step is EffectDef.ReturnToOwnersHand && step == effect && candidate is Permanent { IsToken: false }) return (value + 1) / 2;
            return step is EffectDef.GrantKeywords && candidate is Permanent saved && TurnChangePolicy.SavesNow(step, saved, game)
                ? SacrificeTradePolicy.Value(saved) : value;
        }

        double? Sum(IEnumerable<EffectDef> parts, ModeJudge.View view)
        {
            double total = 0;
            foreach (var part in parts)
            {
                if (Step(part, view) is not { } value) return null;
                total += value;
            }
            return total;
        }
    }

    internal static bool? WorthSacrificeEntry(GameContext game, ICard card,
        IReadOnlyList<IAdditionalCost>? additional, KickerChoices kicks) =>
        SacrificeEntryGain(game, card, kicks) is { } cards
            ? cards > (additional?.OfType<KickerAdditionalCost>().Sum(cost => cost.KickerCost.CheapestTotal) ?? 0) * 0.25
            : null;

    private static double? SacrificeEntryGain(GameContext game, ICard card, KickerChoices kicks)
    {
        if (kicks.Total == 0) return null;
        int? gain = null;
        foreach (var ability in card.Abilities)
        {
            if (ability is not TriggeredAbility { Program: TriggerProgram.FrameProgram
                { Frame: { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked kicked,
                    Effect: EffectDef.PlayerSacrifices { Who: Drawers.Each { Group: DamagedPlayers.Each } } edict } } }
                || !kicked.Matches(kicks)) continue;
            gain = gain.GetValueOrDefault() + SacrificeWorth.OnEntry(edict, game, card);
        }
        return gain is { } worth ? Cards(worth) : null;
    }

    private static double Cards(int value) => value / (double)CreatureSacrificeActivationPolicy.PointsPerCard;
}
