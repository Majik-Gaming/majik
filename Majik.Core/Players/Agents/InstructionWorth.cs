using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values a bound instruction from public state and the targets the rules offer.</summary>
public static class InstructionWorth
{
    /// <summary>Whether target choice and cast evaluation should value all steps on the same permanent together.</summary>
    public static bool JudgesBoundTarget(EffectDef.Instructions steps) =>
        SequenceWorth.BoundPart(steps) is not null && SequenceWorth.Supports(steps);

    /// <summary>Whether the instruction pays the caster independently of a target.</summary>
    internal static bool HasIndependentPayoff(EffectDef step) =>
        step is EffectDef.Draw or EffectDef.GainLife { Who: null or Drawers.You }
            or EffectDef.CreateCreatureTokens;

    /// <summary>Values the best legal choice for the one shared slot, including no target when allowed.</summary>
    public static bool BoundTargetHasValue(EffectDef.Instructions steps, GameContext game,
        IEnumerable<object> candidates, bool optional) =>
        optional && SequenceWorth.Of(steps, game, null, null) > 0
        || candidates.Any(candidate => WorthBindingTarget(steps, game, candidate));

    private static bool WorthBindingTarget(EffectDef.Instructions steps, GameContext game, object candidate)
    {
        // A payoff beside a bound instruction cannot pay for a loss on its target (CR 608.2c).
        if (candidate is Permanent permanent && SequenceWorth.BoundPart(steps) is { } bound
            && !ReferenceEquals(steps, bound) && BoundStepWorth.For(bound, game, permanent, source: false) < 0)
            return false;
        return SequenceWorth.Of(steps, game, null, candidate) > 0;
    }

    /// <summary>Whether a joined cast costs too much life or time (CR 704.5a, 614.10a).</summary>
    internal static bool HoldsJoinedSelfCost(EffectDef? effect, ICard source, GameContext game) =>
        effect is EffectDef.Instructions { Steps.Count: >= 2 } joined
        && joined.Steps.Any(static step => step is EffectDef.DealDamage { Players: DamagedPlayers.You }
            or EffectDef.LoseLife { Who: LifeLosers.You } or EffectDef.SkipTurns)
        && SequenceWorth.Supports(joined)
        && SequenceWorth.Of(joined, game, source, null) <= 0;

    internal static TurnChange? ObservedTurnChange(EffectDef? effect, Player you, ICard? spell = null,
        Permanent? source = null, bool sacrificesSource = false, Permanent? target = null, Permanent? payment = null)
    {
        // A size that is set is a change only of a creature: nothing is known of it before one is named.
        if (SizeSetBy(effect) is { } set)
            return (target ?? (set.Subject is null ? source : null)) is { } creature
                ? Resized(set, creature, chooser: you) : null;
        if (effect is null || (TurnChangeRows.Of(effect) ?? OrderedSteps.TurnChangeOf(effect)) is not { } change) return null;
        if (change.Amount is not { } amount) return change;
        var forecast = (target is null ? null : amount.ForecastOnTarget(target))
            ?? (payment is null ? null : amount.ForecastOnPayment(payment))
            ?? AmountForecast.For(amount, you, spell as Card, source, sacrificesSource);
        if (forecast is not { } observed) return null;
        var magnitude = Math.Max(0, observed);
        return change with { Power = checked(change.Power * magnitude), Toughness = checked(change.Toughness * magnitude) };
    }

    /// <summary>The base power and toughness <paramref name="effect"/> sets on a target, alone or before steps that change
    /// no size; null for any other effect.</summary>
    internal static EffectDef.BecomeForm? SizeSetBy(EffectDef? effect)
    {
        if (effect is EffectDef.Instructions { Steps: [var first, ..] }) effect = first;
        return effect is EffectDef.BecomeForm { SaysBaseSize: true } form ? form : null;
    }

    // CR 613.4b–d: compare the setter with the current 7b value. Modifiers and counters stay, and switches go last.
    internal static CharacteristicsView SizeBasis(Game.Game game)
    {
        var board = LegacyBoard.CaptureForCombat(game);
        return LayerEngine.ComputeThrough(board.Board, board.Effects, Sublayer.PtSet);
    }

    internal static TurnChange? Resized(EffectDef.BecomeForm set, Permanent creature,
        CharacteristicsView? basis = null, int? x = null, Player? chooser = null, EffectContext? context = null)
    {
        var power = Amount(set.Power);
        var toughness = Amount(set.Toughness);
        if (set.Power is not null && power is null || set.Toughness is not null && toughness is null
            || creature.Controller?.Game is not { } game) return null;
        var row = (basis ?? SizeBasis(game))[creature.Ref];
        var p = power is { } pSet ? pSet - (row.Power ?? 0) : 0;
        var t = toughness is { } tSet ? tSet - (row.Toughness ?? 0) : 0;
        if (set.ChooseSizeValue && chooser is not null)
        {
            if (PrefersToughness(creature, chooser, p, t)) p = 0;
            else t = 0;
        }
        if (creature.ActiveEffects?.Compute(creature) is CreatureCharacteristics { Switched: true }) (p, t) = (t, p);
        return new(set.Who, p, t, [.. set.Keywords]);

        int? Amount(QuantityDef? amount) => amount is null ? null : context is not null ? amount.Evaluate(context)
            : amount.Printed ?? (amount == QuantityDef.AnnouncedX ? x
                : chooser is not null && set.Who is Affected.ThisObject
                    ? AmountForecast.For(amount, chooser, source: creature) : null);
    }

    // CR 608.2d: evaluate the two printed options only for the agent making the choice.
    internal sealed record SizeChoice(Permanent Target, int Power, int Toughness)
        : DecisionContext(DecisionReason.Modes, $"Set the base power or base toughness of {Target.Name}?")
    {
        internal IReadOnlyList<int> Choose(Player chooser)
        {
            var basis = chooser.Game is { } game ? SizeBasis(game)[Target.Ref] : null;
            return [basis is not null && PrefersToughness(Target, chooser,
                Power - (basis.Power ?? 0), Toughness - (basis.Toughness ?? 0)) ? 1 : 0];
        }
    }

    private static bool PrefersToughness(Permanent creature, Player chooser, int powerDelta, int toughnessDelta)
    {
        var switched = creature.ActiveEffects?.Compute(creature) is CreatureCharacteristics { Switched: true };
        var powerChoice = SizeValue(creature, chooser, switched ? 0 : powerDelta, switched ? powerDelta : 0);
        var toughnessChoice = SizeValue(creature, chooser, switched ? toughnessDelta : 0, switched ? 0 : toughnessDelta);
        return toughnessChoice > powerChoice;
    }

    private static int SizeValue(Permanent creature, Player chooser, int power, int toughness)
    {
        var own = creature.Controller == chooser;
        if (TurnChangePolicy.Dies(creature, toughness)) return own ? int.MinValue : int.MaxValue;
        if (own && toughness < 0 && TurnChangePolicy.LosesCombatAfterShrink(creature, chooser, toughness))
            return int.MinValue;
        var change = (long)power + toughness;
        return (int)Math.Clamp(own ? change : -change, int.MinValue + 1L, int.MaxValue - 1L);
    }

    internal static BotIntent SizeOffer(EffectDef.BecomeForm set, EffectContext context)
    {
        foreach (var affected in set.Who.Resolve(context))
            if (Affecting.Permanent(affected, set.Who) is { } creature
                && Resized(set, creature, context: context) is { } change
                && SizeValue(creature, context.Controller, change.Power, change.Toughness) > 0)
                return BotIntent.Buff;
        return BotIntent.NoBenefit;
    }

    internal static int? DamageAmount(EffectDef? effect, Player you, Card? spell = null, Permanent? source = null,
        bool sacrificesSource = false) =>
        effect is EffectDef.WhereX bound && bound.CountedDamage() is not null
            ? AmountForecast.For(bound.Amount, you, spell, source, sacrificesSource)
            : effect is EffectDef.DealDamage { Amount: QuantityDef.SourcePower or QuantityDef.SourceToughness } damage
                ? AmountForecast.For(damage.Amount, you, spell, source, sacrificesSource) : null;

    internal static bool Prefers(object candidate, int value, object? current, int currentValue, EffectDef? effect = null) =>
        current is null || value > currentValue || value == currentValue
            && candidate is Player player && current is Player before
            && (effect?.PrefersTiedTarget(player, before, value) ?? OpponentThreat.HasLessLife(player, before));

    internal static (int Value, object? Aim)? OfActivation(ActivatedAbility ability, GameContext game,
        Func<Permanent, bool>? givesUp = null)
    {
        if (ability is not { Definition: ActivatedAbilityDef frame, Source: ICard source }) return null;
        if (ColorChangeWorth.ChangesColors(frame.Effect) && source is Permanent changing
            && SourceActionActivation.IsPending(ability, changing, game)) return (0, null);
        if (ShieldAndLifeX.Applies(ability))
        {
            var (value, aim, _) = ShieldAndLifeX.ForActivation(game, ability, givesUp);
            return (value, aim);
        }
        if (source is Permanent permanent && SourceActionActivation.Value(ability, frame.Effect, game, permanent, givesUp) is { } own)
            return (own, null);
        if (frame.Effect is EffectDef.Instructions sequence)
        {
            if (frame.Targets.Count == 2 && JoinedTargetWorth.Value(sequence, slot => frame.Targets[slot], game,
                    new TargetChooser(game.Self, source), givesUp, frame.Timing.SorcerySpeed) is { } joinedValue) return joinedValue;
            if (!SequenceWorth.Supports(sequence, out var createsPredefinedTokens)) return null;
            if (createsPredefinedTokens && !PredefinedTokensWorth.CanTap(ability, game)) return (0, null);
        }
        else if (!frame.Effect.HasInstructionValue) return null;
        if (frame.Targets is [var target])
        {
            var candidates = TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, source));
            var unchosen = target.Min == 0 && frame.Effect is EffectDef.Instructions optional
                ? Math.Max(0, SequenceWorth.Of(optional, game, source, null, givesUp)) : 0;
            var best = (Value: unchosen, Aim: (object?)null);
            foreach (var candidate in candidates)
            {
                if (candidate is Permanent p && givesUp?.Invoke(p) == true) continue;
                var value = frame.Effect is EffectDef.Instructions joined
                    ? SequenceWorth.Of(joined, game, source, candidate, givesUp)
                    : SweepForecast.NamesAPlayersGroup(frame.Effect)
                        ? SweepForecast.OfNamed(frame.Effect, frame.Effect.DamageSentenceSlot!.Value, game, source, candidate)
                        : frame.Effect is EffectDef.PreventDamage shield
                        ? DamageShieldWorth.ForTarget(game, shield, candidate, activation: ability, givesUp: givesUp)
                        : frame.Effect is EffectDef.PreventAllDamageThisTurn turnShield
                            ? TurnDamageWorth.For(game, turnShield, source, candidate, givesUp)
                            : frame.Effect is EffectDef.RedirectDamage redirect
                                ? DamageRedirectTargets.Value(game, redirect, source, candidate)
                                : frame.Effect is EffectDef.CreateRole role && givesUp is not null
                                    ? RoleAndIncubatorPolicy.RoleGain(role, game, candidate)
                                    : frame.Effect.InstructionTargetValue(game, candidate) ?? 0;
                if (value > unchosen && Prefers(candidate, value, best.Aim, best.Value, frame.Effect))
                    best = (value, candidate);
            }
            return best;
        }

        return (frame.Effect.ActivationInstructionValue(game, source, ability, givesUp), null);
    }

    public static int? ActivationGain(IActivatedAbility ability, GameContext game)
    {
        if (TapOrUntapActivation.Worth(game, ability) is { } tapOrUntap) return tapOrUntap;
        if (ability is ActivatedAbility delayed && EndStepActivationWorth.Best(delayed, game) is { } priced)
            return priced.Value;
        if (BorrowedCreaturePolicy.ActivationGain(ability, game) is { } control) return control;
        if (SwitchPowerAndToughnessPolicy.ActivationGain(ability, game) is { } change) return change;
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef { Effect: var effect } } concrete
            || !effect.HasInstructionValue && GroupDamageWorth.SweepIn(effect) is null
                && GroupDamageWorth.AnnouncedShapeOf(effect) is null
                && !SourceActionActivation.ReturnsForLife(effect, ability)
                && !RoleAndIncubatorPolicy.Judges(effect, ability.Source)
                && (effect is not EffectDef.Instructions joined || !JoinedTargetWorth.Reads(joined))
            || ability.Costs.Any(cost => cost is ISacrificeChoiceCost)) return null;
        if (SkipTurnWorth.WorthPumping(ability, game) is { } lethal)
            return lethal ? SacrificeGain.Win : 0;
        if (GroupDamageWorth.SweepIn(effect) is var (group, _))
            return GroupDamageWorth.ForActivation(concrete, game, group);
        if (GroupDamageWorth.AnnouncedShapeOf(effect) is { } swept)
            return GroupDamageWorth.BestX(concrete, game, swept, game.SuggestedActivationX
                ?? Game.Activating.ActivationTargetPreview.LargestX(concrete, game, game.Self.Game?.Services.Effects)
                ?? 0).Value;
        // A change that is gone at cleanup is a matter of timing, which the shared policy judges whole.
        if (OrderedSteps.TurnChangeOf(effect) is not null && TurnChangePolicy.Judges(ability)) return null;
        // Mana spent on a bound or attached change before the bot's own main phase is missing for the spells of the turn.
        if ((effect is EffectDef.Instructions bound && SequenceWorth.BoundPart(bound) is not null
                || AttachedHostActionWorth.WaitsForMainPhase(effect, game))
            && game.ActivePlayer == game.Self && game.CurrentPhase is StepStateType.Upkeep or StepStateType.Draw
            && ability.Costs.Any(cost => cost is ManaCostCost)) return 0;
        // A spell discarded for a token has its own valuation, which considers how soon the spell could be cast.
        if (effect is EffectDef.CreatePredefinedTokens && ability.Costs.Any(cost => cost is DiscardSelfCost)) return null;
        return ValuedActivationGain(concrete, effect, game);
    }

    // Keep the source-capturing sacrifice forecast off the path of abilities this policy does not judge.
    private static int? ValuedActivationGain(ActivatedAbility ability, EffectDef effect, GameContext game)
    {
        var source = ability.Source as Permanent;
        var selfSacrifice = ability.Definition is ActivatedAbilityDef frame && frame.Costs.Any(c => c is CostDef.SacrificeSelf or CostDef.ExileSelf);
        if (OfActivation(ability, game, selfSacrifice ? p => p == source : null) is not { } judged) return null;
        var price = LifeGainRiderPolicy.ManaPrice(effect, ability, game.Self);
        if (effect is EffectDef.CounterSpell or EffectDef.PreventAllDamageThisTurn or EffectDef.PreventDamage or EffectDef.RedirectDamage)
            price += ability.Costs.OfType<ManaCostCost>().Sum(cost => cost.CostFor(game.Self).CheapestTotal);
        if (effect is EffectDef.PreventDamage && judged.Aim is not null)
            price += BotLifePolicy.LifePaidBy(new PriorityAction.ActivateAbility(ability, []));
        if (selfSacrifice && source is not null)
            price += effect is EffectDef.LookAndTakeToHand
                && CurrentCharacteristics.HasType(source, Cards.Types.CardType.Land)
                && !ObjectCostActivationPolicy.NeedsTheLand(source, game.Self)
                ? SacrificeTradePolicy.CostOfGivingUpSpareLand(source)
                : SacrificeTradePolicy.CostOfGivingUp(source);
        if (ability.Costs.OfType<IChooseCardToDiscardCost>().FirstOrDefault()?.EligibleDiscards(game.Self) is { Count: > 0 } hand
            && !DiscardCostPolicy.IsSurplusLand(game.Self, DiscardCostPolicy.Choose(game.Self, hand))
            && !ProliferateActivationPolicy.IsWorthACard(ability, game.Self, game.AllPlayers))
            price += effect is EffectDef.PreventAllDamageThisTurn
                ? Math.Max(CreatureSacrificeActivationPolicy.PointsPerCard,
                    SacrificeTradePolicy.CardValue(DiscardCostPolicy.Choose(game.Self, hand)))
                : CreatureSacrificeActivationPolicy.PointsPerCard;
        // CR 107.4f: a point for each life that a Phyrexian symbol takes when no mana pays for it.
        if (judged.Value > price) price += BotLifePolicy.PhyrexianLifeNeeded(new PriorityAction.ActivateAbility(ability, []), game.Self);
        return judged.Value == int.MinValue ? int.MinValue : judged.Value - price;
    }
}
