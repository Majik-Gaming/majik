using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// What a sacrifice buys, in <see cref="SacrificeTradePolicy.Value"/> points: the one reader of the effect for
/// <see cref="CreatureSacrificeActivationPolicy"/>. It reads the ability's definition where one says it, else the
/// printed line (CR 602.1a "[Cost]: [Effect]") or the spell's text. Null when nothing in it is read.
/// </summary>
public static class SacrificeGain
{
    /// <summary>The gain that ends the game, or takes an opponent out of it.</summary>
    public const int Win = 1_000_000;

    /// <summary>A land searched for: a little more than the one a cost takes, as it is the one wanted.</summary>
    private const int LandFound = 9;

    private const string Number = @"(a|an|one|two|three|four|five|six|seven|ten|\d+)";

    private static readonly Regex Draw = Rx(@"\bdraws?\s+" + Number + @"\s+cards?\b");
    private static readonly Regex DamageAny = Rx(@"(\d+)\s+damage\s+to\s+(any target|target creature|target player|target opponent|target attacking|target blocking|itself)");
    private static readonly Regex DamageOpponents = Rx(@"(\d+)\s+damage\s+to\s+each\s+opponent");
    private static readonly Regex LoseLife = Rx(@"\b(?:(each opponent)|target player|target opponent|target players each)\s+loses?\s+(\d+)\s+life\b");
    private static readonly Regex Edict = Rx(@"\bsacrifices?\s+a\s+creature\b");
    // Not "return target artifact card from ...", and not a condition the policy does not read.
    private static readonly Regex Remove = Rx(@"\b(?<how>destroy|exile|return)\s+(?:up to one )?target\s+(?<what>(?:(?:nonland|attacking|blocking|tapped)\s+)?(?:creature|artifact|enchantment|land|planeswalker|spacecraft|permanent)(?:(?:,\s*|\s+or\s+|,\s*or\s+)(?:creature|artifact|enchantment|land|planeswalker|spacecraft))*)(?=\s*(?:[.,;]|$|and\b|to its owner|an opponent controls|you don't control))");
    private static readonly Regex ManaValueAtMost = Rx(@"mana value (\d+) or less");
    private static readonly Regex Reanimate = Rx(@"\breturns?\s+(?<what>[^.]*?)\s+from\s+your\s+graveyard\b");
    internal static readonly Regex MinusCounter = Rx(@"-1/-1\s+counter\s+on\s+(up\s+to\s+one\s+)?target\s+creature");
    private static readonly Regex SelfCounter = Rx(@"(?<n>a|one|two|three)\s+\+1/\+1\s+counters?\s+on\s+(it|itself|self|this creature|this vehicle|this artifact|~)(?!\w)");
    private static readonly Regex EachCounter = Rx(@"(?<n>a|one|two)\s+\+1/\+1\s+counters?\s+on\s+each\s+(?<kind>\w+)\s+you\s+control");
    private static readonly Regex PowerToOpponents = Rx(@"damage equal to the sacrificed creature's power to each opponent");
    private static readonly Regex DrawPower = Rx(@"draw cards equal to the sacrificed creature's power");
    private static readonly Regex TargetCounter = Rx(@"(?<n>a|one|two|three)\s+\+1/\+1\s+counters?\s+on\s+target\b");
    private static readonly Regex Pump = Rx(@"\bgets?\s+\+(?<p>\d+)/\+(?<t>\d+)\b[^.]*until end of turn");
    internal static readonly Regex TargetShrink = Rx(@"\btarget creature gets -\d+/-(?<t>\d+)\b");
    private static readonly Regex Keyword = Rx(@"\bgains?\s+(flying|trample|first strike|double strike|deathtouch|lifelink|haste|vigilance|menace|fear|intimidate|reach|shadow|hexproof|shroud|indestructible)\b");
    private static readonly Regex Protect = Rx(@"\b(?:it|this creature|~)\s+gains\s+(indestructible|hexproof|shroud)\b");
    private static readonly Regex Tokens = Rx(@"\bcreates?\s+" + Number + @"\s+(?:tapped\s+)?(\d+)/(\d+)\b");
    private static readonly Regex ResourceToken = Rx(@"\bcreates?\s+" + Number + @"\s+(?:tapped\s+)?(treasure|clue|food|blood|map)\s+tokens?\b");
    private static readonly Regex Look = Rx(@"\b(?:scry|surveil)\s+(\d+)\b");
    private static readonly Regex GainLife = Rx(@"\bgains?\s+(\d+)\s+life\b");
    private static readonly Regex SearchLand = Rx(@"search your library for (up to two )?[^.]*\bland cards?\b");
    private static readonly Regex SearchCreature = Rx(@"search your library for [^.]*\bcreature card");
    private static readonly Regex Search = Rx(@"search (your )?library|\btutor\b");
    private static readonly Regex UpgradeBy = Rx(@"(?:equal to (\d+) plus|X is (\d+) plus)");
    private static readonly Regex CounterSpell = Rx(@"\bcounter target\b");
    private static readonly Regex CannotBlock = Rx(@"can't block this turn");
    private static readonly Regex ExileGraveyards = Rx(@"exile all (cards from all )?graveyards");

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>What is given up for one use after another: <paramref name="InOrder"/> as the bot gives them up,
    /// <paramref name="Each"/> at a time, <paramref name="Times"/> uses at most this turn.</summary>
    private readonly record struct Payment(IReadOnlyList<Permanent> InOrder, int Each, int Times)
    {
        public Permanent Fodder => InOrder[0];

        public bool Takes(Permanent permanent, int uses)
        {
            for (var i = 0; i < Math.Min(uses * Each, InOrder.Count); i++)
                if (ReferenceEquals(InOrder[i], permanent)) return true;
            return false;
        }
    }

    /// <summary>What the ability buys with the first of <paramref name="eligible"/> (the order it would give
    /// them up in). <see cref="int.MinValue"/>: activating would lose (a draw beyond the library).</summary>
    public static int? OfAbility(IActivatedAbility ability, ISacrificeChoiceCost cost, Player self,
        IReadOnlyList<Player> players, IReadOnlyList<Permanent> eligible) =>
        OfAbility(ability, cost, self, players, eligible, out _);

    /// <param name="aim">What the gain counts on being targeted, or null when that does not matter.</param>
    internal static int? OfAbility(IActivatedAbility ability, ISacrificeChoiceCost cost, Player self,
        IReadOnlyList<Player> players, IReadOnlyList<Permanent> eligible, out object? aim)
    {
        aim = null;
        if (ability is not ActivatedAbility concrete || ability.Source is not ICard source) return null;
        // Used again this turn only when nothing else is spent and it has no limit of its own (CR 602.5b).
        var repeatable = !concrete.OnceEachTurn && ability.Costs.All(c => c is ISacrificeChoiceCost);
        var payment = new Payment(eligible, cost.SacrificeCount,
            repeatable ? Math.Max(1, eligible.Count / cost.SacrificeCount) : 1);
        var fodder = eligible[0];
        if (concrete.Definition is ActivatedAbilityDef definition)
        {
            if (definition.Effect is EffectDef.DealDamage && definition.Targets is [var damageTarget]
                && ObjectAmountWorth.SacrificeAmount(definition.Effect, fodder) is { } damage
                && self.Game is { } damageGame)
            {
                var view = new GameContext(self, players, self, 0, null, damageGame.Services.Stack);
                var candidates = TargetEvaluator.Candidates(damageTarget, view, new TargetChooser(self, source))
                    .Where(candidate => !ReferenceEquals(candidate, fodder)).ToArray();
                return ObjectAmountWorth.Damage(self, source, damage, candidates, out aim);
            }

            if (TreasureExileActivationPolicy.Judges(ability)) return null;

            if (source is Permanent attacker && self.Game is { } combatGame && definition.Targets is [var blockerTarget]
                && definition.Effect is EffectDef.RestrictCombat { Who: Affected.Target { Slot: 0 },
                    Requirement: { Action: DeclarationAction.Block, Opposite: Affected.ThisObject } })
            {
                if (payment.Takes(attacker, 1)) return 0;
                var view = new GameContext(self, players, combatGame.Services.Effects.ActivePlayer ?? self,
                    0, combatGame.CurrentStep, combatGame.Services.Stack);
                if (ForcedBlockForecast.For(view) is not { } fights) return 0;
                var fight = fights.BestBlock([attacker], TargetEvaluator.Candidates(blockerTarget, view, new TargetChooser(self, source))
                    .OfType<Permanent>().Where(blocker => !payment.Takes(blocker, 1)));
                aim = fight.Blocker;
                return fight.Worth;
            }

            if (definition.Targets is [var controlled] && self.Game is { } controlGame
                && BorrowedCreaturePolicy.ControlOf(definition.Effect) is { TargetSlot: 0, Duration: var duration }
                && duration != DurationDef.UntilEndOfTurn)
            {
                var view = new GameContext(self, players, self, 0, null, controlGame.Services.Stack);
                var stolen = BorrowedCreaturePolicy.BestTarget(controlled, view, source, definition.Effect);
                aim = stolen.Aim;
                return stolen.Value;
            }

            // A count of permanents leaves out everything the cost takes, not only the source (CR 602.2b, 608.2h).
            if (SacrificeTokenGain.Counted(definition.Effect, ability, self, payment.InOrder, payment.Each) is { } tokens)
                return tokens;

            if (definition.Effect.HasInstructionValue && self.Game?.Services.Stack is { } liveStack
                && InstructionWorth.OfActivation(concrete, new GameContext(self, players, self, 0, null, liveStack),
                    permanent => payment.Takes(permanent, 1)) is { } instruction)
            {
                aim = instruction.Aim;
                // Removing one player does not justify sacrificing a blocker that another can kill us through.
                if (instruction.Value < Win) return instruction.Value;
                var opponents = CardData.ContextOpponents.Of(players, self).Where(o => !o.HasLost).ToList();
                // A group instruction counts one win for each player it finishes, not which of them fall.
                var ends = aim is Player falling ? EndsWell(falling, opponents, self)
                    : aim is not null || instruction.Value / Win >= opponents.Count
                        || !opponents.Any(o => OpponentThreat.CanWinSoon(self, o));
                return ends ? instruction.Value : Win - 1;
            }

            if (definition.Effect is EffectDef.Sequence
                {
                    Steps: [EffectDef.Draw { Count: QuantityDef.SacrificedPower }, EffectDef.Discard discard]
                })
            {
                var draws = Math.Max(0, fodder.GetEffectivePower());
                if (draws > self.Zones.Library.Count) return int.MinValue;
                var discards = Math.Min(discard.Count, self.Zones.Hand.Count + draws);
                return CreatureSacrificeActivationPolicy.PointsPerCard * (draws - discards);
            }

            if (definition.Effect is EffectDef.ReturnCostCard returned)
                return SacrificeTradePolicy.CostOfGivingUp(fodder) + ReturnCostCardPolicy.Net(fodder, self, returned.Under);

            // CR 400.3, 400.7: the source in its owner's hand is kept; the bots' return rule says when that is wanted.
            if (definition.Effect is EffectDef.ReturnSelfToOwnersHand) return SacrificeTradePolicy.Value(source);

            if (ReturnToHandActivationPolicy.ReturnsOwnTarget(definition))
            {
                var fixedSacrifices = TargetPoolDefaults.SacrificedByCosts(ability);
                return ReturnToHandActivationPolicy.BestReturnGain(concrete, self, players,
                    permanent => payment.Takes(permanent, 1) || fixedSacrifices.Contains(permanent), out aim);
            }

            // One fixed draw or life gain. A draw from an empty library loses the game (CR 704.5b).
            if (definition.Effect is EffectDef.Draw { Count: QuantityDef.Fixed cards })
                return cards.Value > self.Zones.Library.Count
                    ? int.MinValue
                    : CreatureSacrificeActivationPolicy.PointsPerCard * cards.Value;
            if (definition.Effect is EffectDef.GainLife { Who: null or Drawers.You } gain
                && (gain.Amount.ForecastOnPayment(fodder) ?? gain.Amount.Printed) is { } gained)
            {
                var life = self.PreviewLifeGain(Math.Max(0, gained));
                return self.Game is { } lifeGame && ChosenSourceShieldWorth.LifeAvertsLoss(new GameContext(self, players,
                    lifeGame.Services.Effects.ActivePlayer ?? self, 0, lifeGame.CurrentStep, lifeGame.Services.Stack), self, life)
                    ? Win : life;
            }
            // A point for each card looked at (CR 701.22, 701.25); a mill is worth nothing to a bot that reads no
            // graveyard (CR 701.17).
            if (definition.Effect is EffectDef.LibraryLook { Count: QuantityDef.Fixed looks })
                return Math.Min(looks.Value, self.Zones.Library.Count);
            if (definition.Effect is EffectDef.Mill) return 0;

            // CR 400.2: the hand is the bot's own to read. The card it would put in, or nothing bought.
            if (definition.Effect is EffectDef.MayPutFromHand { MaximumManaValue: null, MaximumCount: null } entry)
                return HandEntryPolicy.Best(entry.Eligible(self, cap: null)) is { } best ? SacrificeTradePolicy.Value(best) : 0;

            if (definition.Effect is EffectDef.PutCounters put
                && put.Counter == CounterType.PlusOnePlusOne
                && Recipients(put.Who, source, self, fodder) is { } recipients)
                return CreatureSacrificeActivationPolicy.CounterBonus * put.Count * recipients;

            if (DoubleCountersPolicy.SacrificeTarget(definition) is { } doubling)
            {
                if (self.Game?.Services.Stack is not { } stack) return 0;
                var now = new GameContext(self, players, self, turnNumber: 0, currentPhase: null, stack);
                var fixedSacrifices = TargetPoolDefaults.SacrificedByCosts(ability);
                var value = DoubleCountersPolicy.BestTargetValue(doubling.Effect, doubling.Spec, new TargetChooser(self, source), now,
                    permanent => payment.Takes(permanent, 1) || fixedSacrifices.Contains(permanent), out aim);
                return (int)Math.Min(Win - 1, CreatureSacrificeActivationPolicy.CounterBonus * value);
            }

            // CR 115.1: what a targeted removal buys is read from its own target filter, not its words.
            if (TargetedRemovalActivationPolicy.PicksOf(definition) is { } picks)
            {
                var best = TargetedRemovalActivationPolicy.Removable(definition, picks, source, self, players)
                    .MaxBy(SacrificeTradePolicy.Value);
                aim = best;
                // Only an opponent's permanent is worth removing: with none, nothing is bought.
                return best is null ? 0 : SacrificeTradePolicy.Value(best);
            }
        }

        if (concrete.Definition is ActivatedAbilityDef { Effect: var effect } && TurnChangeRows.Of(effect) is { } change)
        {
            if (change.Amount is QuantityDef.SacrificedPower)
                change = InstructionWorth.ObservedTurnChange(effect, self, payment: fodder)!;
            return TurnChangeGain(change, source, self, players, payment, out aim);
        }

        var described = string.Join(" ", concrete.Effects.Select(e => e.Description));
        var line = PrintedEffect(source, (cost as ICost)?.Description ?? (cost as IAdditionalCost)?.Description);
        return Read(line ?? described, source, self, players, payment, out aim)
            ?? (line is null ? null : Read(described, source, self, players, payment, out aim));
    }

    internal static bool WorthResolutionPayment(EffectDef effect, EffectContext context, SacrificeFilteredCost cost)
    {
        if (cost.EligiblePermanents(context.Controller).FirstOrDefault() is not { } fodder) return false;
        var gain = OfResolution(effect, context, fodder);
        return (gain > 0 || (effect is not EffectDef.ReturnFromGraveyard { Who: Affected.YourGraveyardCards }))
            && gain > SacrificeTradePolicy.CostOfGivingUp(fodder);
    }

    // This forecast is local to the new resolution prices. In particular, land searches from
    // other abilities retain the search policy they already use.
    internal static bool WorthOfferedPrice(CostDef price, EffectDef benefit, EffectContext context, SacrificeFilteredCost cost)
    {
        if (price is CostDef.Sacrifice former && ResolutionCostWords.OriginalSacrifice(former))
            return WorthResolutionPayment(benefit, context, cost);
        var payer = context.Controller;
        var picks = cost.EligiblePermanents(payer).Take(cost.SacrificeCount).ToArray();
        if (picks.Length == 0 || picks.Length != cost.SacrificeCount) return false;
        var gain = benefit.ResolutionTradeValue(context) ?? OfResolution(benefit, context, picks[0]);
        if (gain <= 0) return false;
        var spareLandForTutor = price is CostDef.SacrificeSelf
            && benefit is EffectDef.SearchForLands { Zones: Zones.SearchZones.Library, To: FoundLandsGo.IntoYourHand, Intent: Cards.BotIntent.Tutor }
            && CurrentCharacteristics.HasType(picks[0], CardType.Land)
            && !ObjectCostActivationPolicy.NeedsTheLand(picks[0], payer);
        var givesUp = spareLandForTutor ? SacrificeTradePolicy.CostOfGivingUpSpareLand(picks[0])
            : picks.Sum(SacrificeTradePolicy.CostOfGivingUp);
        return gain > givesUp
            && (gain >= Win || !SacrificeSituation.OpensALethalAttack(payer, payer.Game?.Players ?? [payer], picks));
    }

    internal static int PlayerDamageWorth(int dealt, EffectContext context, Player opponent)
    {
        if (dealt <= 0 || context.SourceCard is not { } source) return 0;
        dealt = StandingDamageForecast.Arriving(opponent.Replacements, opponent, dealt, source);
        return dealt >= opponent.LifeTotal
            ? (EndsWell(opponent, CardData.ContextOpponents.Of(context.Controller.Game?.Players ?? [context.Controller],
                context.Controller).ToList(), context.Controller) ? Win : Win - 1)
            : dealt;
    }

    // CR 118.12: the benefit is measured against the same permanent the picker will give up.
    // The recipients are already fixed by the resolving object's choices.
    internal static int OfResolution(EffectDef effect, EffectContext context, Permanent fodder)
    {
        var self = context.Controller;
        if (SacrificeAttackPolicy.ValueBeforeBlocks(effect, context, fodder) is { } combatGain) return combatGain;
        if (TurnChangeRows.Of(effect) is { } change && context.SourceCard is { } source)
        {
            if (context.SourceHasLeft && change.Who is Affected.ThisObject) return 0;
            return TurnChangeGain(change, source, self, self.Game?.Players ?? [self], new([fodder], 1, 1), out _);
        }
        return effect.ResolutionSacrificeValue(context, fodder)
            ?? (effect.DescribePaymentBenefit() is { Helps: false, Temporary: false } harm
                ? harm.Who.Resolve(context).OfType<Permanent>()
                    .Where(p => p.Controller != self && RequiredTargetsPolicy.Touches(harm, p) && !SacrificeSituation.IsDoomed(p))
                    .Sum(SacrificeTradePolicy.Value)
                : 0);
    }

    /// <summary>What the spell <paramref name="card"/> buys, its sacrifice sentence aside.</summary>
    public static int? OfSpell(ICard card, Player self, IReadOnlyList<Player> players, Permanent fodder) =>
        OfSpell(card, self, players, fodder, out _);

    internal static int? OfSpell(ICard card, Player self, IReadOnlyList<Player> players, Permanent fodder,
        out object? aim, GameContext? context = null)
    {
        if (card is Card { Definition: { } definition } source && self.Game is { } controlGame
            && (definition.AnnouncedFace(source) ?? definition.Faces[0]).Spell is
                { Targets: [var controlled], Effect: EffectDef.GainControl { Duration: null, Recipient: Drawers.You } })
        {
            var view = new GameContext(self, players, self, 0, null, controlGame.Services.Stack);
            var best = TargetEvaluator.Candidates(controlled, view, new TargetChooser(self, card, SourceIsSpell: true))
                .OfType<Permanent>()
                .Where(permanent => permanent.Controller is { } holder && controlGame.AreOpponents(self.Id, holder.Id)
                    && !SacrificeSituation.IsDoomed(permanent))
                .MaxBy(SacrificeTradePolicy.GiveUpValue);
            aim = best;
            return best is null ? 0 : 2 * SacrificeTradePolicy.GiveUpValue(best);
        }

        if (card is Card { Definition: { } printed } casting
            && (printed.AnnouncedFace(casting) ?? printed.Faces[0]).Spell is { Targets: [var target] } typed
            && self.Game is { } game)
        {
            // CR 601.2c, 601.2h: a creature spent on the cast cannot be rescued by the spell.
            if (typed.Effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: 0 } } returned
                && target is { Min: 0, Max: > 1, CountIsX: false })
            {
                var view = context ?? new GameContext(self, players, self, 0, null, game.Services.Stack);
                var chooser = new TargetChooser(self, card, SourceIsSpell: true);
                var candidates = TargetEvaluator.Candidates(target, view, chooser)
                    .Where(candidate => !ReferenceEquals(candidate, fodder)).ToArray();
                aim = null;
                return BounceWorth.Pick(returned, view, candidates, target.Min, target.Max, null).Worth;
            }

            if (typed.Effect.CountedDamage() is not null
                && ObjectAmountWorth.SacrificeAmount(typed.Effect, fodder) is { } damage)
            {
                var view = new GameContext(self, players, self, 0, null, game.Services.Stack);
                var chooser = new TargetChooser(self, card, SourceIsSpell: true);
                var candidates = TargetEvaluator.Candidates(target, view, chooser)
                    .Where(candidate => !ReferenceEquals(candidate, fodder)).ToArray();
                return ObjectAmountWorth.Damage(self, card, damage, candidates, out aim);
            }

            // CR 402.3, 701.9: only the hand size and the power of the creature about to be paid are relevant.
            if (typed.Effect is EffectDef.PlayersDiscard { Who: Drawers.Target { Slot: 0 }, UnlessKind: null,
                    Amount: DiscardAmount.Fixed or DiscardAmount.PaidPower } discard)
            {
                var view = new GameContext(self, players, self, 0, null, game.Services.Stack);
                var chooser = new TargetChooser(self, card, SourceIsSpell: true);
                var count = Math.Max(0, discard.Quantity?.ForecastOnPayment(fodder) ?? discard.Count);
                var most = 0;
                aim = null;
                foreach (var candidate in TargetEvaluator.Candidates(target, view, chooser).OfType<Player>())
                {
                    var loss = DiscardWorth.For(self, candidate, count);
                    if (loss <= most) continue;
                    (most, aim) = (loss, candidate);
                }
                return CreatureSacrificeActivationPolicy.PointsPerCard * most;
            }
        }

        if (TargetEffect.PrintedEffect(card) is EffectDef.WhereX { Amount: QuantityDef.SacrificedPower } bound
            && InstructionWorth.ObservedTurnChange(bound, self, payment: fodder) is { } change)
            return TurnChangeGain(change, card, self, players, new([fodder], 1, 1), out aim);

        if (DefinedCastValue(card, self, players, fodder) is { } defined)
        {
            aim = null;
            return defined;
        }

        var text = string.Join(" ", SacrificeSituation.OracleOf(card)
            .Split('\n', '.')
            .Where(s => !s.Contains("additional cost", StringComparison.OrdinalIgnoreCase)
                && !s.Contains("rather than pay", StringComparison.OrdinalIgnoreCase)
                && !s.Contains("Flashback", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Trim() + "."));
        return Read(text, card, self, players, new Payment([fodder], 1, 1), out aim);
    }

    private static int? DefinedCastValue(ICard card, Player self, IReadOnlyList<Player> players, Permanent fodder)
    {
        if (card is not Card { Definition: { } definition } printed) return null;
        var face = definition.AnnouncedFace(printed) ?? definition.Faces[0];
        // CR 601.2a: a card cast from the graveyard for a printed price is judged there, before it moves.
        if (CastWayDef.RequiredOf(face) is null
            && (card.Zone != ZoneType.Graveyard || CastWayDef.GraveyardOf(card) is null)) return null;
        if (face.Spell is not { } spell)
            return card is Permanent permanent ? SacrificeTradePolicy.Value(permanent) : null;

        // Added mana is worth the card it can pay for, on the scale of CardValue. A bot casts such a spell only for a
        // follow-up (CastJudge.AddsManaForNothing), so here it is weighed against what it sacrifices.
        if (spell.Effect is EffectDef.AddFixedMana added)
            return ManaCounts.Of(ManaCost.Parse(added.Mana)).Total * 2;

        var change = spell.Effect.DescribeRecipientChange();
        if (change is { Helps: false, Who: Affected.Each group, Damage: > 0 } sweep)
        {
            int Loss(Permanent subject) => ReferenceEquals(subject, fodder) || SacrificeSituation.IsDoomed(subject)
                || !group.Includes(subject, self) || CombatAbilities.HasIndestructible(subject)
                || subject.GetEffectiveToughness() - subject.MarkedDamage > sweep.Damage!.Value
                    ? 0 : SacrificeTradePolicy.GiveUpValue(subject);

            return players.Where(player => !player.HasLost).Sum(player =>
                (player == self ? -1 : 1) * player.Zones.Battlefield.CardsView.OfType<Permanent>().Sum(Loss));
        }
        if (self.Game is not { } game) return null;

        // The opposing permanents the spell's own words may name (CR 601.2c).
        IEnumerable<Permanent> Opposing(TargetSpec spec) => TargetEvaluator.Candidates(spec,
                new GameContext(self, players, self, turnNumber: 0, currentPhase: null, game.Services.Stack),
                new TargetChooser(self, card, SourceIsSpell: true))
            .OfType<Permanent>()
            .Where(subject => subject.Controller is { } opponent && game.AreOpponents(self.Id, opponent.Id)
                && !SacrificeSituation.IsDoomed(subject));

        // A removal whose next instruction is for that permanent's controller buys the best one it may name.
        if (spell.Effect is EffectDef.ThenForTargetController { Slot: var slot } && change is { Helps: false } removal)
            return Opposing(spell.Targets[slot]).Where(subject => RequiredTargetsPolicy.Touches(removal, subject))
                .Select(SacrificeTradePolicy.GiveUpValue).DefaultIfEmpty(0).Max();

        if (change is not { Helps: false, Who: Affected.Target target, Shrink: > 0 } shrink
            || (uint)target.Slot >= spell.Targets.Count || spell.Targets[target.Slot] is not { Min: > 1 } spec) return null;

        return Opposing(spec).Where(subject => ShrinksToDeath(subject, shrink.Shrink))
            .Select(SacrificeTradePolicy.GiveUpValue).OrderDescending().Take(spec.Min).Sum();
    }

    // CR 602.1a — the effect of the printed "[Cost]: [Effect]" line whose cost sacrifices what this one does.
    private static string? PrintedEffect(ICard source, string? costWords)
    {
        string? only = null;
        var lines = 0;
        foreach (var line in SacrificeSituation.OracleOf(source).Split('\n'))
        {
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) continue;
            var cost = line[..colon];
            if (!cost.Contains("acrifice", StringComparison.OrdinalIgnoreCase)) continue;
            if (costWords is { Length: > 0 } && cost.Contains(costWords, StringComparison.OrdinalIgnoreCase))
                return line[(colon + 2)..];
            only = line[(colon + 2)..];
            lines++;
        }
        return lines == 1 ? only : null;
    }

    private static int? Read(string effect, ICard source, Player self, IReadOnlyList<Player> players,
        Payment payment, out object? aim)
    {
        var fodder = payment.Fodder;
        object? target = null;
        aim = null;
        var text = string.IsNullOrEmpty(source.Name)
            ? effect
            : effect.Replace("on " + source.Name, "on ~", StringComparison.OrdinalIgnoreCase);
        var opponents = players.Where(p => !ReferenceEquals(p, self) && !p.HasLost).ToList();
        var board = opponents.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().ToList();
        var total = 0;
        var read = false;
        void Add(int points)
        {
            read = true;
            total = points >= Win || total >= Win ? Win : total + points;
        }

        // What is leaving anyway buys nothing, and an ability of the bot's own that is taking it loses its only
        // target when this one takes it first (CR 608.2b).
        int Best(IEnumerable<Permanent> targets) =>
            (target = targets.Where(p => CanTarget(p, self, source) && !SacrificeSituation.IsDoomed(p)).MaxBy(p => SacrificeTradePolicy.Value(p))) is { } best
                ? SacrificeTradePolicy.Value(best)
                : 0;
        int BestShrink(int amount) => Best(board.Where(c => ShrinksToDeath(c, amount)));
        // CR 613.1d: what is a creature now (an animated land too), at its current toughness.
        int BestDamage(int amount) => Best(board.Where(c => c.IsEffectivelyCreature() && !CombatAbilities.HasIndestructible(c)
            && c.GetEffectiveToughness() - c.MarkedDamage <= amount));
        // The uses it takes to bring the opponent down, against those it has; public information only.
        bool Falls(Player opponent, int amount, bool damage, bool targets)
        {
            if (amount <= 0 || targets && !CanTarget(opponent, self, source)) return false;
            var reached = damage ? StandingDamageForecast.Arriving(opponent.Replacements, opponent, amount, source) : amount;
            var total = (int)Math.Min(int.MaxValue, (long)amount * payment.Times);
            return opponent.LifeTotal <= (long)reached * payment.Times
                && (!damage || StandingDamageForecast.Arriving(opponent.Replacements, opponent, total, source) >= opponent.LifeTotal);
        }

        if (Draw.Match(text) is { Success: true } d)
        {
            // CR 704.5b: a draw from an empty library loses the game.
            var cards = Count(d.Groups[1].Value);
            if (cards > self.Zones.Library.Count && !text.Contains("target player draws", StringComparison.OrdinalIgnoreCase))
                return int.MinValue;
            Add(CreatureSacrificeActivationPolicy.PointsPerCard * cards);
        }
        if (MinusCounter.IsMatch(text)) Add(BestShrink(1));
        if (TargetShrink.Match(text) is { Success: true } shrink) Add(BestShrink(Count(shrink.Groups["t"].Value)));
        if (DamageAny.Match(text) is { Success: true } dmg)
        {
            var n = Count(dmg.Groups[1].Value);
            var toPlayer = dmg.Groups[2].Value.Contains("any", StringComparison.OrdinalIgnoreCase)
                || dmg.Groups[2].Value.Contains("player", StringComparison.OrdinalIgnoreCase);
            var toCreature = !dmg.Groups[2].Value.Contains("player", StringComparison.OrdinalIgnoreCase);
            // Felling any one of these ends well, so any of them is a right target.
            var finished = toPlayer
                ? opponents.Where(o => Falls(o, n, damage: true, targets: true) && EndsWell(o, opponents, self)).ToList()
                : [];
            var kill = finished.Count == 0 && toCreature ? BestDamage(n) : 0;
            var face = toPlayer && opponents.Any(o => CanTarget(o, self, source)) ? n : 0;
            Add(finished.Count > 0 ? Win : Math.Max(kill, face));
            // Damage to a player goes to the one the bot would choose.
            target = finished.Count > 0 ? finished : kill > face ? target : null;
        }
        if (DamageOpponents.Match(text) is { Success: true } all)
        {
            var n = Count(all.Groups[1].Value);
            Add(opponents.All(o => Falls(o, n, damage: true, targets: false)) ? Win : n * opponents.Count);
        }
        if (LoseLife.Match(text) is { Success: true } lose)
        {
            var n = Count(lose.Groups[2].Value);
            var every = lose.Groups[1].Success;
            var finished = every ? [] : opponents
                .Where(o => Falls(o, n, damage: false, targets: true) && EndsWell(o, opponents, self)).ToList();
            var kills = every ? opponents.All(o => Falls(o, n, damage: false, targets: false)) : finished.Count > 0;
            if (finished.Count > 0) target ??= finished;
            Add(kills ? Win : every ? n * opponents.Count : n);
        }
        if (Edict.IsMatch(text) && !text.Contains("you sacrifice", StringComparison.OrdinalIgnoreCase))
            Add(board.Where(c => c.IsEffectivelyCreature()).Select(c => SacrificeTradePolicy.Value(c)).DefaultIfEmpty(0).Min());
        // Only an opponent's permanent is worth removing: with none, nothing is bought.
        if (Remove.Match(text) is { Success: true } remove)
            Add(Best(board.Where(c => IsOfKind(c, remove.Groups["what"].Value)
                && !(ShieldCounter.SurvivesDestroy(c)
                    && remove.Groups["how"].Value.Equals("destroy", StringComparison.OrdinalIgnoreCase)))));
        if (Reanimate.Match(text) is { Success: true } back)
            Add(back.Groups["what"].Value.Contains(source.Name ?? "~", StringComparison.OrdinalIgnoreCase)
                || back.Groups["what"].Value.Contains("this card", StringComparison.OrdinalIgnoreCase)
                ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(source)
                : self.Zones.Graveyard.GetCards()
                    .Where(c => !ReferenceEquals(c, source) && IsCardOfKind(c, back.Groups["what"].Value))
                    .Select(SacrificeTradePolicy.CardValue).DefaultIfEmpty(0).Max());
        if (SelfCounter.Match(text) is { Success: true } own)
            Add(ReferenceEquals(source, fodder) ? 0 : CreatureSacrificeActivationPolicy.CounterBonus * Count(own.Groups["n"].Value));
        if (TargetCounter.Match(text) is { Success: true } aimed)
            Add(self.Zones.Battlefield.GetCards().OfType<Permanent>()
                    .Any(p => p.IsEffectivelyCreature() && !ReferenceEquals(p, fodder))
                ? CreatureSacrificeActivationPolicy.CounterBonus * Count(aimed.Groups["n"].Value)
                : 0);
        if (EachCounter.Match(text) is { Success: true } each)
        {
            var kind = each.Groups["kind"].Value;
            var subtype = Enum.TryParse<CardSubtype>(kind, ignoreCase: true, out var parsed) ? parsed : (CardSubtype?)null;
            Add(CreatureSacrificeActivationPolicy.CounterBonus * Count(each.Groups["n"].Value)
                * self.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => !ReferenceEquals(p, fodder)
                    && (subtype is { } s ? CurrentCharacteristics.HasSubtype(p, s) : p.IsEffectivelyCreature())));
        }
        var thrown = Math.Max(0, fodder.GetEffectivePower());
        if (PowerToOpponents.IsMatch(text))
            Add(opponents.All(o => Falls(o, thrown, damage: true, targets: false)) ? Win : thrown * opponents.Count);
        if (DrawPower.IsMatch(text)) Add(CreatureSacrificeActivationPolicy.PointsPerCard * thrown);
        var pump = Pump.Match(text);
        if (pump.Success)
            Add(PumpGain(Helped(source, self, text.TrimStart().StartsWith("target", StringComparison.OrdinalIgnoreCase)),
                together: false, Count(pump.Groups["p"].Value), Count(pump.Groups["t"].Value),
                text.Contains("gains trample", StringComparison.OrdinalIgnoreCase), self, opponents, payment, out target));
        if (Keyword.IsMatch(text) && !pump.Success) Add(0);
        if (Protect.Match(text) is { Success: true } protect)
            Add(Kept(source, fodder, protect.Groups[1].Value));
        if (Tokens.Match(text) is { Success: true } made)
            Add(Count(made.Groups[1].Value) * (Count(made.Groups[2].Value) + Count(made.Groups[3].Value)));
        if (ResourceToken.Match(text) is { Success: true } resource)
            Add(Count(resource.Groups[1].Value) * 2);
        if (Look.Match(text) is { Success: true } look) Add(Math.Min(Count(look.Groups[1].Value), self.Zones.Library.Count));
        if (GainLife.Match(text) is { Success: true } life) Add(Count(life.Groups[1].Value));
        if (SearchLand.Match(text) is { Success: true } lands)
            Add((lands.Groups[1].Success ? 2 : 1) * LandFound);
        else if (SearchCreature.IsMatch(text) && UpgradeBy.Match(text) is { Success: true } up)
            Add(SacrificeTradePolicy.GiveUpValue(fodder) + CreatureSacrificeActivationPolicy.PointsPerCard);
        else if (Search.IsMatch(text))
            Add(SacrificeTradePolicy.GiveUpValue(fodder) + 1);
        if (CounterSpell.IsMatch(text)) Add(BestOpposingSpell(self));
        if (CannotBlock.IsMatch(text))
            Add(self.Game?.Combat is { BlockersDeclared: false } fight && fight.AttackingCreatures().Count > 0
                ? CreatureSacrificeActivationPolicy.PointsPerCard
                : 0);
        if (ExileGraveyards.IsMatch(text))
            Add(GraveyardHateActivationPolicy.ThreatValue(self, players, self.Game?.Services.Stack));
        aim = target;
        return read ? total : null;
    }

    private static int BestOpposingSpell(Player self) =>
        self.Game is not { } game
            ? 0
            : game.Services.Stack.GetAll().OfType<ISpell>()
                .Where(s => !ReferenceEquals(s.Controller, self))
                .Select(s => SacrificeTradePolicy.CardValue(s.Card) + CreatureSacrificeActivationPolicy.PointsPerCard)
                .DefaultIfEmpty(0)
                .Max();

    /// <summary>Whether <paramref name="falling"/> leaving the game is worth everything: it is the last opponent, or
    /// none of the others can then kill <paramref name="self"/> with the board they have.</summary>
    internal static bool EndsWell(Player falling, IReadOnlyList<Player> opponents, Player self) =>
        opponents.All(o => ReferenceEquals(o, falling) || !OpponentThreat.CanWinSoon(self, o));

    // Rules 508.1, 704.5a, 704.5c, 704.6c. Compare a new unblocked attack with material
    // in card-value points. One third of the defender's remaining life is worth one card.
    internal static int OpenAttack(Permanent attacker, GameContext game)
    {
        const int lifeValue = 3 * CreatureSacrificeActivationPolicy.PointsPerCard;
        var opponents = CardData.ContextOpponents.Of(game.AllPlayers, game.Self).ToArray();
        var strikes = CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1;
        var best = 0;
        foreach (var defender in opponents)
        {
            if (!OpponentThreat.CanAttackSeat(attacker, defender, afterCleanup: false)
                || !AttackRewardPolicy.CanHitPlayerUnblocked(attacker, defender)) continue;
            var damage = strikes * StandingDamageForecast.Arriving(defender.Replacements, defender,
                attacker.CombatDamagePower(), attacker, combat: true);
            var harm = OpponentThreat.HarmOf(attacker, damage);

            if (harm.Kills(defender) || OpponentThreat.CommanderKills(defender, attacker, damage))
            {
                if (EndsWell(defender, opponents, game.Self)) return Win;
                continue;
            }

            var points = (long)harm.Life * lifeValue / Math.Max(1, defender.LifeTotal);
            best = Math.Max(best, (int)Math.Min(lifeValue, points));
        }
        return best;
    }

    internal static bool ShrinksToDeath(Permanent creature, int amount) =>
        creature.IsEffectivelyCreature() && (creature.GetEffectiveToughness() <= amount // CR 704.5f
            || !CombatAbilities.HasIndestructible(creature)
                && creature.GetEffectiveToughness() - creature.MarkedDamage <= amount);

    /// <summary>What a keyword the source gains keeps: the source, when that stops what is taking it.</summary>
    private static int Kept(ICard source, Permanent fodder, string keyword) =>
        source is Permanent saved && !ReferenceEquals(saved, fodder) && SacrificeSituation.SavedBy(saved, keyword)
            ? SacrificeTradePolicy.GiveUpValue(saved)
            : 0;

    // CR 115.4: hexproof, shroud and protection, as the engine asks it.
    internal static bool CanTarget(object target, Player self, ICard source) =>
        TargetEvaluator.CanTarget(target, new TargetChooser(self, source));

    private static List<Permanent> Helped(ICard source, Player self, bool anyOfThem) =>
        !anyOfThem && source is Permanent itself && itself.IsEffectivelyCreature()
            ? [itself]
            : self.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Where(p => self.Game?.Combat?.IsAttackingOrBlocking(p) == true && CanTarget(p, self, source))
                .ToList();

    /// <summary>A power, toughness or keyword change until end of turn, from its definition: a shrink buys the
    /// creatures it kills, a keyword what it saves, and a pump what <see cref="PumpGain"/> says.</summary>
    private static int TurnChangeGain(TurnChange change, ICard source, Player self, IReadOnlyList<Player> players, Payment payment, out object? aim)
    {
        aim = null;
        var opponents = players.Where(p => !ReferenceEquals(p, self) && !p.HasLost).ToList();
        if (change.Toughness < 0)
        {
            var dead = players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
                .Where(p => !payment.Takes(p, 1) && ShrinksToDeath(p, -change.Toughness)
                    && (change.Who is Affected.Each each ? each.Includes(p, self) : CanTarget(p, self, source))
                    && !SacrificeSituation.IsDoomed(p))
                .ToLookup(p => ReferenceEquals(p.Controller, self));
            if (change.Who is not Affected.Target)
                return dead[false].Sum(p => SacrificeTradePolicy.Value(p)) - dead[true].Sum(p => SacrificeTradePolicy.Value(p));
            aim = dead[false].MaxBy(p => SacrificeTradePolicy.Value(p));
            return aim is null ? 0 : SacrificeTradePolicy.Value(aim);
        }

        // A recipient that is none of these is not read, so it helps nobody.
        List<Permanent> helped = [];
        if (change.Who is Affected.ThisObject) helped = Helped(source, self, anyOfThem: false);
        if (change.Who is Affected.Target) helped = Helped(source, self, anyOfThem: true);
        if (change.Who is Affected.Each group)
            helped = self.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => group.Includes(p, self)).ToList();
        var saved = change.Who is Affected.ThisObject
            ? change.Keywords.Select(k => Kept(source, payment.Fodder, k)).DefaultIfEmpty(0).Max()
            : 0;
        return Math.Max(saved, PumpGain(helped, change.Who is Affected.Each, change.Power, change.Toughness,
            change.Keywords.Contains("Trample"), self, opponents, payment, out aim));
    }

    /// <summary>
    /// A pump until end of turn is worth only what it changes in this combat, once blocks are known (CR 509):
    /// damage that gets through, a creature it then kills, or one it then keeps, for the one use a bot makes of it
    /// in a turn; or the game, when as many uses as can be paid for make the attack lethal. What is given up along
    /// the way neither attacks nor is helped. Outside combat it buys nothing.
    /// </summary>
    private static int PumpGain(IReadOnlyList<Permanent> helped, bool together, int power, int toughness, bool tramples,
        Player self, IReadOnlyList<Player> opponents, Payment payment, out object? aim)
    {
        aim = null;
        if (self.Game?.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat) return 0;
        var best = 0;
        object? bestAim = null;
        void Consider(int points, Permanent creature)
        {
            if (points <= best) return;
            (best, bestAim) = (points, creature);
        }

        foreach (var creature in helped)
        {
            if (!combat.IsAttackingOrBlocking(creature) || payment.Takes(creature, 1)) continue;
            if (combat.IsAttacking(creature) && combat.DefenderOf(creature) is Player defender && power > 0
                && (!combat.IsBlocked(creature) || tramples || CombatAbilities.HasTrample(creature)))
            {
                if (Through(combat, defender, null, 0, false, payment, 0).Kills(defender)) continue;
                if (EndsWell(defender, opponents, self))
                    for (var uses = 1; uses <= payment.Times && !payment.Takes(creature, uses); uses++)
                        if (Through(combat, defender, together ? helped : [creature], power * uses, tramples, payment, uses).Kills(defender))
                        {
                            aim = creature;
                            return Win;
                        }
                if (!combat.IsBlocked(creature)) Consider(power, creature);
            }
            if (combat.IsAttacking(creature) && !combat.IsBlocked(creature)) continue;

            var against = SacrificeSituation.Fighting(combat, creature);
            foreach (var other in against)
            {
                var needed = other.GetEffectiveToughness() - other.MarkedDamage;
                var now = SacrificeSituation.Fighting(combat, other).Where(f => !payment.Takes(f, 1)).Sum(f => f.CombatDamagePower());
                if (now < needed && now + power >= needed && !CombatAbilities.HasIndestructible(other))
                    Consider(SacrificeTradePolicy.Value(other), creature);
            }
            var incoming = against.Sum(a => a.CombatDamagePower());
            var left = creature.GetEffectiveToughness() - creature.MarkedDamage;
            if (incoming >= left && incoming < left + toughness && !CombatAbilities.HasIndestructible(creature))
                Consider(SacrificeTradePolicy.GiveUpValue(creature), creature);
        }
        aim = bestAim;
        return best;
    }

    /// <summary>What this attack does to <paramref name="defender"/> after <paramref name="uses"/> uses, with
    /// <paramref name="helped"/> that much stronger: life or poison (CR 702.90b), what a trampler has left after its
    /// blockers (CR 702.19b) and what reaches the defender after visible replacements (CR 615–616).</summary>
    private static OpponentThreat.Harm Through(CombatState combat, Player defender, IReadOnlyList<Permanent>? helped, int more,
        bool tramples, Payment payment, int uses)
    {
        var harm = new OpponentThreat.Harm();
        Permanent? last = null;
        var assignedLife = 0;
        foreach (var attacker in combat.AttackingCreatures(defender))
        {
            if (payment.Takes(attacker, uses) || !ReferenceEquals(combat.DefenderOf(attacker), defender)) continue;
            var pumped = helped?.Contains(attacker) == true;
            var dealt = attacker.CombatDamagePower() + (pumped ? more : 0);
            var strikes = 1;
            if (!combat.IsBlocked(attacker))
                strikes = CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1;
            else if (pumped && tramples || CombatAbilities.HasTrample(attacker))
                dealt -= combat.BlockersOf(attacker).Sum(b => Math.Max(0, b.GetEffectiveToughness() - b.MarkedDamage));
            else continue;
            if (dealt <= 0) continue;
            var arriving = strikes * StandingDamageForecast.Arriving(defender.Replacements, defender, dealt, attacker, combat: true);
            harm += OpponentThreat.HarmOf(attacker, arriving);
            if (OpponentThreat.HarmOf(attacker, arriving).Life > 0)
            {
                assignedLife += dealt * strikes;
                last = attacker;
            }
        }

        // A replacement keyed to the defender's last life may apply only once their earlier damage is counted.
        if (last is not null && harm.TakesTheLastLife(defender))
        {
            var aggregate = StandingDamageForecast.Arriving(defender.Replacements, defender, assignedLife, last, combat: true);
            return harm with { Life = Math.Min(harm.Life, aggregate) };
        }
        return harm;
    }

    /// <summary>Whether a card in a graveyard is of the kind the words name; none for words not read.</summary>
    private static bool IsCardOfKind(ICard card, string kinds)
    {
        if (ManaValueAtMost.Match(kinds) is { Success: true } most
            && SacrificeTradePolicy.CardValue(card) > 2 * Count(most.Groups[1].Value)) return false;
        bool Named(string word) => kinds.Contains(word, StringComparison.OrdinalIgnoreCase);
        // CR 700.6
        if (Named("historic"))
            return HistoricCharacteristics.Matches(card);
        var types = Enum.GetValues<CardType>().Where(t => Named(t.ToString())).ToList();
        return types.Count > 0 ? types.Any(t => CurrentCharacteristics.HasType(card, t))
            : kinds.EndsWith("target card", StringComparison.OrdinalIgnoreCase)
                || Named("permanent card") && CurrentCharacteristics.IsPermanentCard(card);
    }

    /// <summary>Whether <paramref name="p"/> is of the kind a target or group names ("creature or planeswalker").</summary>
    internal static bool IsOfKind(Permanent p, string kinds)
    {
        var land = CurrentCharacteristics.HasType(p, CardType.Land);
        if (kinds.Contains("nonland", StringComparison.OrdinalIgnoreCase) && land) return false;
        bool Named(string word) => kinds.Contains(word, StringComparison.OrdinalIgnoreCase);
        return Named("permanent")
            || (Named("creature") && p.IsEffectivelyCreature())
            || (Named("artifact") && CurrentCharacteristics.HasType(p, CardType.Artifact))
            || (Named("enchantment") && CurrentCharacteristics.HasType(p, CardType.Enchantment))
            || (Named("planeswalker") && p.IsEffectivePlaneswalker())
            || (Named("spacecraft") && CurrentCharacteristics.HasSubtype(p, CardSubtype.Spacecraft))
            || (kinds.Contains("land", StringComparison.OrdinalIgnoreCase) && !Named("nonland") && land);
    }

    /// <summary>How many of <paramref name="self"/>'s permanents would get the counters once
    /// <paramref name="fodder"/> is gone; null for a recipient the policy does not read.</summary>
    private static int? Recipients(Affected who, object? source, Player self, Permanent fodder)
    {
        var left = self.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => !ReferenceEquals(p, fodder));
        if (who is Affected.ThisObject) return ReferenceEquals(source, fodder) ? 0 : 1;
        if (who is Affected.Each each) return left.Count(p => each.Includes(p, self));
        if (who is Affected.Target) return left.Any(p => p.IsEffectivelyCreature()) ? 1 : 0;
        return null;
    }

    internal static int Count(string word) => word.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1,
        "two" => 2,
        "three" => 3,
        "four" => 4,
        "five" => 5,
        "six" => 6,
        "seven" => 7,
        "ten" => 10,
        var n => int.Parse(n, CultureInfo.InvariantCulture),
    };
}
