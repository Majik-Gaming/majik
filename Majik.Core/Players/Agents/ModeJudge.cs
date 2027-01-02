using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Primitives;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one judge of the modes of a modal spell (CR 601.2b, 700.2): a mode is worth what its typed effect does to
/// the best legal targets now, the same in the choice as in the check before the cast. It reads only the chooser's own
/// hand and what every player sees. Not a rule of the game: every mode it passes over stays legal.
/// </summary>
public static class ModeJudge
{
    /// <summary>What to look for or where to put a card in a library. The top is for the player's own card, the bottom for an
    /// opponent's. "Choose land or nonland" as a spell resolves: a land while the player is short of them. The player's hand is
    /// visible to that player. The library is still hidden when the decision is made (CR 401.2, 608.2c).</summary>
    public static int? ChooseLibraryKind(Player? player, IReadOnlyList<string> options,
        IReadOnlyList<BotIntent>? intents = null)
    {
        if (player is null) return null;
        if (options.SequenceEqual(Zones.LibrarySearch.ZoneChoices)) return 0;
        if (options.SequenceEqual(Definitions.LibraryPlace.Ends)) return intents is [BotIntent.BenefitsOpponent, _] ? 1 : 0;
        var replacement = ReferenceEquals(options, Zones.LibraryRevealUntil.DrawOrReveal);
        if (!replacement && !options.SequenceEqual(Zones.LibraryRevealUntil.Kinds)) return null;
        if (replacement && intents is [_, BotIntent.BenefitsOpponent, _]) return 0;
        var hasLandInHand = player.Zones.Hand.CardsView.Any(static card => CurrentCharacteristics.HasType(card, CardType.Land));
        var lands = player.Zones.Battlefield.CardsView.Count(static card => CurrentCharacteristics.HasType(card, CardType.Land));
        var needsLand = !hasLandInHand && lands < 4;
        if (replacement) return needsLand || WantsMissingColor(player) ? 1 : 2;
        return needsLand ? 0 : 1;
    }

    private static bool WantsMissingColor(Player player) => MissingColors(player) != ManaTypes.None;

    private static ManaTypes MissingColors(Player player)
    {
        var heldLandColors = ManaTypes.None;
        var wanted = ManaTypes.None;
        foreach (var card in player.Zones.Hand.CardsView)
        {
            if (!CurrentCharacteristics.HasType(card, CardType.Land))
            {
                wanted |= ManaCouldProduce.TypesOf(ManaCost.Parse(card.ManaCost ?? "")) & ManaTypes.Colors;
                continue;
            }
            foreach (var ability in card.Abilities.OfType<Abilities.IManaAbility>())
                heldLandColors |= ManaCouldProduce.TypesOf(ability.ManaGenerated);
        }
        return wanted == ManaTypes.None ? ManaTypes.None
            : wanted & ~(heldLandColors | ManaCouldProduce.Of(player, ReflectedLands.YouControl, colorsOnly: true));
    }

    /// <summary>Prefer a needed land drop or a spell within reach. Only offered cards and the player's resources matter.</summary>
    public static ICard? PickQualifiedSearch(Player player, IReadOnlyList<ICard> offered)
    {
        if (offered.Count <= 1) return offered.FirstOrDefault();
        if (offered.All(BasicLand.Is))
        {
            var missing = MissingColors(player);
            foreach (var card in offered)
                foreach (var ability in card.Abilities.OfType<Abilities.IManaAbility>())
                    if ((missing & ManaCouldProduce.TypesOf(ability.ManaGenerated)) != ManaTypes.None) return card;
            return offered[0];
        }
        var lands = player.Zones.Battlefield.CardsView.Count(static card =>
            card is Permanent { IsPresentOnBattlefield: true } && CurrentCharacteristics.HasType(card, CardType.Land));
        var landInHand = player.Zones.Hand.CardsView.Any(static card => CurrentCharacteristics.HasType(card, CardType.Land));
        var canUse = Math.Max(lands, player.ManaPool.Total);
        ICard? best = null;
        var bestScore = int.MinValue;
        foreach (var card in offered)
        {
            var land = CurrentCharacteristics.HasType(card, CardType.Land);
            var cost = ManaCost.Parse(card.ManaCost ?? "").CheapestTotal;
            var score = land ? (landInHand ? 0 : 2) : cost <= canUse ? 3 : 1;
            if (score > bestScore || score == bestScore && string.CompareOrdinal(card.Name, best!.Name) < 0)
            {
                best = card;
                bestScore = score;
            }
        }
        return best;
    }

    // Worth less than any effect known to do good.
    private const double Unread = 0.1;

    // Can't be chosen, loses the game, or held by the bot's own rules for a spell of these words.
    private const double Never = -1000;

    // Better than anything a mode does to the board.
    private const double Saved = 1000;

    private sealed record Score(int Mode, double Worth, int Draws = 0, int Life = 0,
        List<(Permanent Card, double Worth)>? Removed = null);

    // What the modal spell itself is cast for (CR 601.2b): it leaves less for a spell its mode would let the bot cast. A cast
    // under way for free has an alternative of {0}; the question before it has only the flag (CR 118.9).
    private readonly record struct Price(IAlternativeCost? Alternative, bool Free);

    /// <summary>The best legal distinct modes, with optional modes added only when they improve the choice.</summary>
    /// <param name="holds">Whether the bot would hold the mode read as a spell of its own.</param>
    public static IReadOnlyList<int>? Choose(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        IReadOnlyList<int> offered, int count, Func<SpellDefinition, bool>? holds = null, int? maximum = null,
        int? forecastX = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(offered);
        if (definition.Effect is not EffectDef.Modal modal || definition.Modes.Count != modal.Modes.Count) return null;
        return Select(ctx, self, card, definition, modal, offered, count, maximum ?? count, holds, forecastX,
            new(ctx.Stack.FindCast(card)?.Alternative, Free: false))?.Modes;
    }

    /// <summary>The choice for the spell <paramref name="self"/> is casting now; null when it is casting no modal spell
    /// with these modes. <paramref name="holds"/> is also told the cast.</summary>
    public static IReadOnlyList<int>? Choose(GameContext ctx, Player self, IReadOnlyList<string> modes,
        IReadOnlyList<int> offered, int count, Func<CastInProgress, SpellDefinition, bool>? holds = null, int? maximum = null,
        int? forecastX = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(modes);
        if (ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, self)) is not { } cast
            || (cast.Definition ?? ctx.SpellDefinitions?.Invoke(cast.Card, self)) is not { } definition
            || !definition.Modes.SequenceEqual(modes)) return null;
        return Choose(ctx, self, cast.Card, definition, offered, count,
            holds is null ? null : mode => holds(cast, mode), maximum, forecastX);
    }

    /// <summary>Whether a full legal choice is beneficial, or neutral when the cast itself has value.</summary>
    /// <param name="free">The spell would be cast without paying its mana cost (CR 118.9).</param>
    public static bool Worthwhile(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        Func<SpellDefinition, bool>? holds = null, bool forTheCast = false, IAlternativeCost? alternative = null,
        IReadOnlyList<IAdditionalCost>? additional = null, int? fixedX = null, bool free = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Effect is not EffectDef.Modal modal) return true;
        var worth = ForecastWorth(ctx, self, card, definition, modal, holds, alternative, additional, fixedX, free);
        return worth > 0 || forTheCast && worth >= 0;
    }

    internal static double ForecastWorth(GameContext ctx, Player self, ICard card, SpellDefinition definition,
        EffectDef.Modal modal, Func<SpellDefinition, bool>? holds, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional, int? fixedX, bool free)
    {
        var unavailable = SpellCastFlow.ModeUnavailableReasons(definition, ctx, card);
        var offered = BotModeChoice.Choosable(modal.Modes.Count, unavailable);
        var min = definition.MinModes;
        var max = definition.ModeLimit is { } limit && !limit.Condition.HoldsFor(self, (Card)card)
            ? limit.Otherwise : definition.MaxModes;
        var (reachable, x) = AimedByXPolicy.ForecastModes(ctx, card, definition, offered, min, alternative, additional, fixedX);
        return Select(ctx, self, card, definition, modal, reachable, min, max, holds, x, new(alternative, free))?.Worth ?? Never;
    }

    private static (IReadOnlyList<int> Modes, double Worth)? Select(GameContext ctx, Player self, ICard card,
        SpellDefinition definition, EffectDef.Modal modal, IReadOnlyList<int> offered, int min, int max,
        Func<SpellDefinition, bool>? holds, int? forecastX, Price price)
    {
        min = Math.Max(1, min);
        if (max < min || offered.Count < min) return null;
        var remaining = offered.Where(index => (uint)index < (uint)modal.Modes.Count).Distinct()
            .Order().Select(index => Value(ctx, self, card, definition, modal, index, holds, offered, max > 1, forecastX, price)).ToList();
        return SelectScores(remaining, self, min, max);
    }

    internal static IReadOnlyList<int>? ChooseForTrigger(GameContext view, TriggeredAbility trigger,
        IReadOnlyList<int> offered, int min, int max)
    {
        if (trigger is not { Source: ICard card, Definition.Effect: EffectDef.Modal modal }) return null;
        var chooser = TargetChooser.ForTrigger(trigger);
        var scores = new List<Score>(offered.Count);
        foreach (var index in offered)
            scores.Add(AbilityValue(view, card, modal.Modes[index], chooser, index));
        return SelectScores(scores, chooser.Controller, min, max, keepLastCard: true)?.Modes;
    }

    internal static double EntryModeWorth(GameContext view, ICard card, EffectDef.Modal modal,
        EntryReturnPolicy.EntryValues? entries = null)
    {
        var chooser = new TargetChooser(view.Self, card);
        var scores = new List<Score>(modal.Modes.Count);
        for (var index = 0; index < modal.Modes.Count; index++)
            if (ModeCanBeAnnounced(view, modal.Modes[index], chooser))
                scores.Add(AbilityValue(view, card, modal.Modes[index], chooser, index, entries));
        // CR 603.3d: a trigger that has too few legal modes never enters the stack.
        return SelectScores(scores, view.Self, modal.Min, modal.Max, keepLastCard: true)?.Worth ?? 0;
    }

    internal static bool MaySurviveEntryMode(GameContext view, ICard card, EffectDef.Modal modal,
        EntryReturnPolicy.EntryValues? entries)
    {
        // CR 700.2. One safe untargeted choice suffices. Avoid searching the entire battlefield again
        // for each candidate that would have a choice of its own on returning.
        if (modal is { Min: 1, Max: 1 })
            for (var i = 0; i < modal.Modes.Count; i++)
                if (modal.Modes[i] is { Targets.Count: 0 } mode)
                {
                    var score = AbilityValue(view, card, mode, new TargetChooser(view.Self, card), i, entries);
                    if (Increment(score, [], view.Self, 0, 0, keepLastCard: true) > Never) return true;
                }
        return EntryModeWorth(view, card, modal, entries) > Never;
    }

    private static bool ModeCanBeAnnounced(GameContext view, ModeDef mode, TargetChooser chooser)
    {
        foreach (var spec in mode.Targets)
            if (spec.Min > 0 && !TargetEvaluator.Candidates(spec, view, chooser).Skip(spec.Min - 1).Any()) return false;
        return true;
    }

    private static Score AbilityValue(GameContext view, ICard card, ModeDef mode, TargetChooser chooser, int option,
        EntryReturnPolicy.EntryValues? entries = null)
    {
        var self = chooser.Controller;
        var effect = mode.Effect;
        var probe = new LibraryTakeProbe(self, card, chooser.X ?? 0, view, [self]);
        var draws = effect.CardsTakenFromLibrary(probe, self);
        // CR 104.2b, 614.11: what replaces a draw from the empty library saves the player, and may win the game.
        if (draws > self.Zones.Library.Count && self.Replacements?.SavesFromEmptyLibrary(self) == true) return new(option, Saved);
        if (effect.EmptiesLibrary(probe, self)) return new(option, Never);
        var life = effect.TakesLife() ? effect.LifeChange(probe, self) : 0;
        var pools = new List<IReadOnlyList<object>>(mode.Targets.Count);
        foreach (var spec in mode.Targets)
        {
            var candidates = TargetEvaluator.Candidates(spec, view, chooser).ToArray();
            if (candidates.Length < spec.Min) return new(option, Never);
            pools.Add(candidates);
        }
        var worth = effect.ModeWorth(new View(view, self, mode.Targets, pools, trackRemoved: false, forecastX: chooser.X ?? 0,
            source: card, entries: entries));
        if (worth == Unread && effect is EffectDef.Instructions joined && SequenceWorth.Supports(joined)
            && pools.Count <= 1)
            worth = pools.Count == 0 ? SequenceWorth.Of(joined, view, card, null)
                : pools[0].Select(target => SequenceWorth.Of(joined, view, card, target)).DefaultIfEmpty(0).Max();
        return new(option, worth + life * 0.05, draws, Math.Min(0, life));
    }

    private static (IReadOnlyList<int> Modes, double Worth)? SelectScores(
        List<Score> remaining, Player self, int min, int max, bool keepLastCard = false)
    {
        if (remaining.Count < min) return null;
        var chosen = new List<int>(max);
        var removed = new HashSet<Permanent>();
        var (worth, draws, life) = (0.0, 0, 0);
        while (chosen.Count < max && remaining.Count > 0)
        {
            var bestWorth = double.NegativeInfinity;
            var bestIndex = 0;
            for (var i = 0; i < remaining.Count; i++)
            {
                var candidate = remaining[i];
                var increment = Increment(candidate, removed, self, draws, life, keepLastCard);
                if (increment <= bestWorth) continue;
                (bestIndex, bestWorth) = (i, increment);
            }
            if (chosen.Count >= min && bestWorth <= 0) break;
            var best = remaining[bestIndex];
            remaining.RemoveAt(bestIndex);
            chosen.Add(best.Mode);
            worth = bestWorth <= Never || worth <= Never ? Never : worth + bestWorth;
            draws += best.Draws;
            life += best.Life;
            if (best.Removed is { } swept)
                foreach (var (permanent, _) in swept) removed.Add(permanent);
        }
        return (chosen, worth);
    }

    private static double Increment(Score score, HashSet<Permanent> removed, Player self, int draws, int life, bool keepLastCard)
    {
        var library = self.Zones.Library.Count;
        var taken = score.Draws + draws;
        if (score.Worth <= Never || taken > library
            || self.LifeTotal + life + score.Life <= 0) return Never;
        // CR 704.5b: drawing the last card survives this resolution, but leaves the next draw empty.
        if (keepLastCard && score.Draws > 0 && taken == library) return Never + 1;
        var worth = score.Worth;
        // A permanent that two chosen group removals would take leaves during the first one in printed order (CR 608.2c).
        if (score.Removed is { } swept)
            foreach (var (permanent, contribution) in swept)
                if (removed.Contains(permanent)) worth -= contribution;
        return worth;
    }

    private static Score Value(GameContext ctx, Player self, ICard card, SpellDefinition definition, EffectDef.Modal modal,
        int index, Func<SpellDefinition, bool>? holds, IReadOnlyList<int> offered, bool canChooseSeveral, int? forecastX,
        Price price)
    {
        var mode = modal.Modes[index];
        var chooser = new TargetChooser(self, card, SourceIsSpell: true, X: forecastX);
        var pools = new List<IReadOnlyList<object>>(mode.Targets.Count);
        foreach (var spec in mode.Targets)
        {
            var pool = TargetEvaluator.Candidates(spec, ctx, chooser).ToList();
            // "... if it's blue": the mode is worth nothing against a target the color spares (CR 608.2c).
            if (mode.Effect is EffectDef.Conditional { Condition: ConditionDef.TargetIs test })
                pool = ConditionalTargetPolicy.Passing(ctx, test, pool);
            // CR 700.2a — a mode without its targets can't be chosen.
            if (pool.Count < spec.Min) return new(index, Never);
            pools.Add(pool);
        }

        if (mode.Effect is EffectDef.DiscardThenDrawThatMany { Selection: EffectDef.RedrawDiscard.WholeHand } whole)
            return HandRedrawPolicy.Gain(ctx, card, whole, mode.Targets) is { } gain
                && !(gain > 0 && holds?.Invoke(definition.OfMode(index)) == true) ? new(index, gain) : new(index, Never);
        if (!HandRedrawPolicy.WorthDoing(ctx, card, mode.Effect, mode.Targets)) return new(index, Never);

        var probe = new LibraryTakeProbe(self, card, forecastX ?? 0, ctx, [self]);
        var draws = mode.Effect.CardsTakenFromLibrary(probe, self);
        if (mode.Effect.EmptiesLibrary(probe, self)) return new(index, Never);
        var life = mode.Effect.TakesLife() ? mode.Effect.LifeChange(probe, self) : 0;
        if (life < 0 && self.LifeTotal + life <= 0) return new(index, Never);
        // The bots' one judge of a cast, asked of the mode as a spell of its own.
        var asSpell = definition.OfMode(index);
        if (LifeLossRule.RefusesCast(ctx, self, card, asSpell, free: false)
            || TurnChangePolicy.HoldsSpell(asSpell, card, self, ctx)
            || CountedDamageWorth.HoldsSpell(ctx, card, asSpell)
            || HoldPayableCounter.Holds(new(ctx, self, card, price.Alternative), asSpell, forecastX, pools))
            return new(index, Never);
        // Rule 402.3: every player knows that a hand is empty. The mode can still fill a required slot.
        if (DiscardWorth.HoldsSpell(asSpell, card, ctx, price.Alternative)) return new(index, 0);
        // A forced sweep still contributes its losses to the full choice. An empty mode can fill a required slot.
        var pricedSweep = canChooseSeveral && mode.Effect is not EffectDef.Sequence && mode.Effect.Removes is not null;
        var view = new View(ctx, self, mode.Targets, pools, pricedSweep,
            GroupTapPolicy.IsGroup(mode.Effect) && CurrentCharacteristics.HasType(card, CardType.Sorcery), forecastX ?? 0);
        if (mode.Effect is EffectDef.OptionalHandRedraw redraw)
            return new(index, WantsRedraw(self, card, redraw) ? 1 : 0);
        // The stand-alone cast check cannot see the graveyard that an earlier chosen mode will stock.
        if (mode.Effect is EffectDef.GrantGraveyardFlashback)
            return new(index, FlashbackWorth(ctx, self, card, modal, index, offered, canChooseSeveral, price));
        var worth = mode.Effect.ModeWorth(view) + life * 0.05;
        if (!pricedSweep && (worth != 0 || draws > 0 || life < 0)
            && (holds?.Invoke(asSpell) == true || CastJudge.OnlyReachesTheWrongSide(asSpell, card, ctx,
                forecastX is { } x ? (spec, aim) => TargetEvaluator.Candidates(spec, ctx, aim with { X = x }) : null)))
            return new(index, Never);
        return new(index, worth, draws, Math.Min(0, life), view.Removed);
    }

    private static bool WantsRedraw(Player self, ICard card, EffectDef.OptionalHandRedraw redraw) =>
        DiscardForDrawPolicy.RedrawGain(self, redraw.Count, card) is > 0;

    private static double FlashbackWorth(GameContext ctx, Player self, ICard source, EffectDef.Modal modal,
        int index, IReadOnlyList<int> offered, bool mayAddModes, Price price)
    {
        if (CastJudge.OpensOwnManaFlashback(ctx, source, price.Alternative, price.Free)) return 1;
        if (!mayAddModes || Effects.ContinuousEffectsService.HasStaticFlashbackProvider(self)
            || !offered.Any(i => (uint)i < (uint)index
                && modal.Modes[i].Effect is EffectDef.OptionalHandRedraw redraw && WantsRedraw(self, source, redraw)))
            return 0;

        // CR 608.2c: an earlier redraw stocks the graveyard for this grant. Forecast with only our own held cards.
        var reserved = price.Free ? ManaCost.Zero : CostReduction.GetEffectiveCost(source, self, ctx.AllPlayers,
            price.Alternative?.AlternativeManaCost, activePlayer: ctx.ActivePlayer);
        var payment = Payments.PaymentContext.For(self).Search;
        return self.Zones.Hand.CardsView.Any(card => card is Card held && !ReferenceEquals(held, source)
            && EffectDef.GrantGraveyardFlashback.Includes(held)
            && CastJudge.CanFundBoth(payment, self, reserved, ManaCost.Parse(held.ManaCost ?? "")))
            ? 0.5 : 0;
    }

    /// <summary>What an effect's worth is read from (<see cref="EffectDef.ModeWorth"/>).</summary>
    internal sealed class View(GameContext ctx, Player self, Seq<TargetSpec> specs, List<IReadOnlyList<object>> pools,
        bool trackRemoved, bool sorcery = false, int forecastX = 0, ICard? source = null,
        EntryReturnPolicy.EntryValues? entries = null)
    {
        internal List<(Permanent Card, double Worth)>? Removed { get; private set; }

        /// <summary>The worth of an effect the judge does not read.</summary>
        public double Unread => ModeJudge.Unread;

        /// <summary>A card drawn or a token made is worth one each; life only when it is short, and nothing when a gain
        /// would be none or a loss (CR 119.7, 614.6).</summary>
        public double GainedLife => self.PreviewLifeGain(1) <= 0 ? 0 : self.LifeTotal <= 8 ? 1 : 0.3;

        internal double NamedGain(EffectDef.GainLife effect)
        {
            var scale = self.LifeTotal <= 8 ? 0.25 : 0.075;
            if (effect is { Amount: QuantityDef.X, Who: Drawers.Target variable })
                return (uint)variable.Slot < (uint)pools.Count && pools[variable.Slot].Contains(self)
                    ? Math.Max(0, LifeGainRiderPolicy.Worth(self, self, forecastX)) * scale : 0;
            if (effect.Amount is not QuantityDef.Fixed amount) return Unread;
            var worth = effect.Who switch
            {
                Drawers.Target target when (uint)target.Slot < (uint)pools.Count =>
                    pools[target.Slot].OfType<Player>().Select(player => LifeGainRiderPolicy.Worth(self, player, amount.Value))
                        .DefaultIfEmpty(0).Max(),
                Drawers.Each group => LifeGainRiderPolicy.GroupWorth(ctx, self, group, amount.Value),
                _ => 0,
            };
            return worth * scale;
        }

        internal double SwitchPowerAndToughness(EffectDef.SwitchPowerAndToughness effect) =>
            SwitchPowerAndToughnessPolicy.Pending(ctx) ? 0 :
            effect.Who is Affected.Target target && (uint)target.Slot < pools.Count
                ? SwitchPowerAndToughnessPolicy.WorthCandidates(ctx, specs[target.Slot], pools[target.Slot], beforeAttacks: sorcery)
                : source is not null ? SwitchPowerAndToughnessPolicy.Gain(ctx, source, effect, specs, spell: true, beforeAttacks: sorcery) : 0;

        internal double DoubleCounters(EffectDef.DoubleCounters effect) =>
            DoubleCountersPolicy.Forecast(effect, ctx, self, null, target => (uint)target.Slot < pools.Count
                ? DoubleCountersPolicy.WorthCandidates(pools[target.Slot], specs[target.Slot].Min, specs[target.Slot].Max,
                    self, effect.Counter)
                : 0) ?? 0;

        /// <summary>One for each card of an opponent's that is worth answering in a graveyard: it works from there, is worth
        /// reanimating, or an opponent's spell or ability already targets it. One less for each such card of the bot's side.
        /// Any other card is worth nothing there, so an exile alone waits (<see cref="GraveyardHateActivationPolicy"/>).</summary>
        internal double GraveyardExile(GraveyardCards what)
        {
            var endangered = GraveyardExileTargetPolicy.Endangered(self);
            return what switch
            {
                GraveyardCards.Target target when (uint)target.Slot < (uint)pools.Count =>
                    Best(target.Slot, pools[target.Slot].OfType<ICard>().Select(Card)),
                GraveyardCards.TargetPlayers target when (uint)target.Slot < (uint)pools.Count =>
                    Best(target.Slot, pools[target.Slot].OfType<Player>().Select(Yard)),
                GraveyardCards.AllOf group => ctx.AllPlayers
                    .Where(player => group.Group == DamagedPlayers.Each || CardData.ContextOpponents.AreOpposed(self, player))
                    .Sum(Yard),
                _ => Unread,
            };

            double Best(int slot, IEnumerable<double> worths) => worths.OrderDescending().Take(specs[slot].Max)
                .Where((worth, index) => index < specs[slot].Min || worth > 0).Sum();
            double Yard(Player player) => player.Zones.Graveyard.CardsView.Sum(Card);
            double Card(ICard card) => card is Permanent { IsToken: true } || card.Owner is not { } owner
                || !GraveyardHateActivationPolicy.UsableFromGraveyard(card) && !endangered.Contains(card) ? 0
                    : CardData.ContextOpponents.AreOpposed(self, owner) ? 1 : -1;
        }

        internal double Proliferation => ProliferatePolicy.Worth(ctx, givesUp: null);

        internal double OpponentsLose(int life) => 0.2 * LifeLossWorth.ForOpponents(ctx, life);

        /// <summary>The best of the slot. A token never comes back, and a card comes back without its counters, so only a new
        /// entry is a gain; one an opponent controls is taken from them (CR 111.7, 400.7).</summary>
        internal double Returned(EffectDef.ExileThenReturn blink, Affected.Target target) =>
            (uint)target.Slot >= (uint)pools.Count ? Unread
                : pools[target.Slot].OfType<Permanent>().Select(permanent =>
                    !ReferenceEquals(permanent.Controller ?? permanent.Owner, self) ? BoardWorth(permanent)
                    : blink.ComesBackUnder(permanent, self)
                        && (entries ??= new(source)).Repeats(permanent, self, ctx.AllPlayers) ? 1
                    : -BoardWorth(permanent)).DefaultIfEmpty(0).Max();

        /// <summary>The damage this shield would stop now, for the best candidate of its slot (CR 615.1).</summary>
        internal double TurnDamageShield(EffectDef.PreventAllDamageThisTurn shield) =>
            shield.JoinedTargetSlot is int slot && (uint)slot < (uint)pools.Count
                ? pools[slot].Select(candidate => TurnDamageWorth.For(ctx, shield, source, candidate)).DefaultIfEmpty(0).Max()
                : TurnDamageWorth.For(ctx, shield, source, null);

        /// <summary>What the shield saves now (CR 615.7): life on the scale of a gain, a creature on the scale of a
        /// removal, the game above both. Nothing while no damage is on its way.</summary>
        internal double DamageShield(EffectDef.PreventDamage shield)
        {
            if (shield.Recipient is Affected.Target target)
                return (uint)target.Slot < (uint)pools.Count ? pools[target.Slot].Select(Saved).DefaultIfEmpty(0).Max() : 0;
            return shield.Players is DamagedPlayers.You or DamagedPlayers.Each ? Saved(self) : 0;

            double Saved(object recipient) => DamageShieldWorth.ForTarget(ctx, shield, recipient, forecastX) switch
            {
                <= 0 => 0,
                >= SacrificeGain.Win => SacrificeGain.Win,
                _ when recipient is Permanent creature && CurrentCharacteristics.IsCreature(creature) => BoardWorth(creature),
                var points => points * (self.LifeTotal <= 8 ? 0.25 : 0.075),
            };
        }

        internal double GroupTap(EffectDef.Tap tap) =>
            Math.Min(2, GroupTapPolicy.Worth(ctx, tap, sorcery, slot => (uint)slot < pools.Count ? pools[slot] : []));

        internal double AttackProtection(EffectDef.ForbidAttack ban) =>
            Math.Min(3, AttackProtectionPolicy.Worth(ctx, ban, slot => (uint)slot < pools.Count ? pools[slot] : []) * 0.4);

        private static readonly EffectDef.RecipientChange GivenUp = new(new Affected.Target(0), Helps: false, Temporary: false);

        internal double Sacrifices(EffectDef.PlayerSacrifices effect)
        {
            if (effect.Who is Drawers.Target target)
                return (uint)target.Slot >= pools.Count || pools[target.Slot].Count == 0 ? 0
                    : pools[target.Slot].OfType<Player>().Select(player => Given(effect, player)).DefaultIfEmpty(0).Max();
            var total = 0.0;
            foreach (var player in SacrificeWorth.Named(effect, ctx, self)) total += Given(effect, player);
            return total;
        }

        // They give up their least valuable one, which is worth nothing when it was leaving or comes back.
        // The others are on the scale of a removal, so a mode is compared like for like.
        private double Given(EffectDef.PlayerSacrifices effect, Player player)
        {
            var total = 0.0;
            foreach (var choice in SacrificeWorth.Picks(effect, player, SacrificeWorth.Count(effect)))
                if (SacrificeTradePolicy.CostOfGivingUp(choice) > 0)
                    total += Signed(choice, self, GivenUp);
            return total;
        }

        /// <summary>The worth of what <paramref name="effect"/> does to the permanents it reaches; null when it names no
        /// group and no target.</summary>
        public double? Recipients(EffectDef effect)
        {
            var change = effect.DescribeRecipientChange();
            if (change is { Who: Affected.Each each } all)
            {
                var total = 0.0;
                foreach (var player in ctx.AllPlayers)
                    foreach (var held in player.Zones.Battlefield.CardsView)
                        if (held is Permanent permanent && each.Includes(permanent, self))
                        {
                            if (all.Destroys && (ShieldCounter.SurvivesDestroy(permanent)
                                || permanent.HasRegenerationShield && effect is EffectDef.Destroy { CantBeRegenerated: false }))
                                continue;
                            var worth = Signed(permanent, self, all);
                            total += worth;
                            if (trackRemoved) (Removed ??= []).Add((permanent, worth));
                        }
                return total;
            }

            if (change is not { Who: Affected.Target target } one || target.Slot >= pools.Count) return null;
            var best = pools[target.Slot].Count == 0 ? 0 : pools[target.Slot].Max(candidate => Signed(candidate, self, one));
            return specs[target.Slot].Min == 0 ? Math.Max(0, best) : best;
        }

        /// <summary>The worth of one named thing, once for each the slot can name: two cards returned are worth more
        /// than one (CR 601.2c).</summary>
        public double EachNamed(Affected who, double one) =>
            who is Affected.Target target && (uint)target.Slot < (uint)pools.Count && specs[target.Slot].Max > 1
                ? one * Math.Min(specs[target.Slot].Max, pools[target.Slot].Count) : one;

        /// <summary>Damage to players beside or instead of permanents (CR 120.1).</summary>
        public double Players(DamagedPlayers players) => players switch
        {
            DamagedPlayers.Opponents => 0.5 * (ctx.AllPlayers.Count - 1),
            DamagedPlayers.Each => 0.5 * (ctx.AllPlayers.Count - 2),
            _ => 0,
        };

        internal int TokenCount(QuantityDef count) => count is QuantityDef.X ? forecastX : count.For(self);

        internal double CountedCreatureTokens(EffectDef.CreateCreatureTokens batch) =>
            AmountForecast.For(batch.Count, self, source as Card, source as Permanent) is { } count
                ? TokenTriggerValue.CountedPoints(batch, self, count) : Unread;

        internal double CountedPredefinedTokens(EffectDef.CreatePredefinedTokens batch) =>
            AmountForecast.For(batch.Count, self, source as Card, source as Permanent) is { } count
                ? PredefinedTokensWorth.AfterReplacements(batch, self, count, givesUp: null) : Unread;

        internal double TokenCopies(EffectDef effect) =>
            TokenCopyPolicy.Worth(effect, ctx, slot => (uint)slot < pools.Count ? pools[slot] : []) ?? Unread;

        /// <summary>A countered spell is worth more the more was paid for it (CR 202.3); an ability is worth one.</summary>
        internal double Counter(int slot) => (uint)slot >= pools.Count ? 0
            : pools[slot].OfType<IStackObject>().Select(target =>
                ctx.Stack.IsResolving(target) || !TargetPoolDefaults.IsCounterable(target) ? 0
                    : ReferenceEquals(target.Controller, self) ? -1
                    : target is Spells.Spell spell ? 1 + Rules.SpellManaValue.Of(spell) * 0.5 : 1).DefaultIfEmpty(0).Max();
    }

    // Good when an effect that helps reaches the bot's own, or one that harms reaches another's.
    private static double Signed(object candidate, Player self, EffectDef.RecipientChange change)
    {
        var own = candidate switch
        {
            Player player => ReferenceEquals(player, self),
            ICard held => ReferenceEquals(held.Controller ?? held.Owner, self),
            IStackObject waiting => ReferenceEquals(waiting.Controller, self),
            _ => false,
        };
        var worth = candidate is Permanent permanent ? BoardWorth(permanent) * Extent(permanent, change) : 1;
        if (change.Destroys && candidate is Permanent land) worth += ExtraMana(land);

        return own == change.Helps ? worth : -worth;
    }

    /// <summary>What a land gives beyond one mana each time it is used: it has no mana value to weigh it by (CR 202.3a).
    /// Mana paid for the mana is taken off, and mana that the land is sacrificed for comes once.</summary>
    internal static int ExtraMana(Permanent permanent) => !CurrentCharacteristics.HasType(permanent, CardType.Land) ? 0
        : Math.Max(0, permanent.EffectiveAbilities.OfType<IManaAbility>()
            .Where(static ability => !ability.CostSacrificesOrDiscards)
            .Select(static ability => ability.ManaGenerated.CheapestTotal - (ability.ExtraCost?.Mana?.CheapestTotal ?? 0))
            .DefaultIfEmpty(0).Max() - 1);

    internal static double BoardWorth(Permanent permanent) => 1 + CurrentCharacteristics.ManaValue(permanent) * 0.2
        + (CurrentCharacteristics.IsCreature(permanent) ? permanent.GetEffectivePower() * 0.2 : 0);

    // How much of the permanent the change is worth: a creature that lives through the damage or the shrinking is hardly
    // hurt (CR 704.5f-g), and what ends with the turn is less than what stays.
    private static double Extent(Permanent permanent, EffectDef.RecipientChange change)
    {
        // CR 701.26a-b: one that is tapped or untapped already is not changed.
        if (change.LeavesTapped == permanent.IsTapped) return 0;
        if (CurrentCharacteristics.IsCreature(permanent) && (change.Damage is > 0 || change.Shrink > 0))
            return permanent.GetEffectiveToughness() - permanent.MarkedDamage > (change.Damage ?? 0) + change.Shrink ? 0.1 : 1;
        return change.Temporary ? 0.3 : 1;
    }
}
