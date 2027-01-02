using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Value a card from a shown library prefix using the same mana forecast as outside-card picks.</summary>
internal static class TopSelection
{
    internal static ICard? Pick(Player self, IReadOnlyList<ICard> eligible) => eligible.Count switch
    {
        0 => null,
        1 => eligible[0],
        _ => OutsideCardPolicy.Best(self, eligible),
    };

    internal static IReadOnlyList<object>? OrderTop(GameContext? game, Player? self, ChoiceRequest request)
    {
        if (game?.SearchPick is { Destination: FoundLandsGo.TopAfterShuffle, Remaining: 0 }
            && request is { Kind: ChoiceKind.Order, Intent: BotIntent.LibraryReorder }) return request.Candidates;
        if (self is null || request is not { Kind: ChoiceKind.Order, Candidates.Count: > 1 }
            || !request.Intent.HasAny(BotIntent.LibraryReorder)
            || request.Candidates[0] is not ICard { Zone: Zones.ZoneType.Library, Owner: { } owner }
            || !request.Candidates.All(item => item is ICard { Zone: Zones.ZoneType.Library } card && card.Owner == owner))
            return null;

        // Each draw brings one of the lands still missing.
        if (self == owner) return Ranked(self, request.Candidates.OfType<ICard>(), LandsMissing(self, self));
        var needsLand = NeedsLand(self, owner);
        return [.. request.Candidates.Where(card => !Helps((ICard)card, needsLand)),
            .. request.Candidates.Where(card => Helps((ICard)card, needsLand))];
    }

    internal static bool ShouldShuffle(Player self, ICard? top) =>
        top?.Owner is { } owner && owner.Zones.Library.Count > 1
            && Helps(top, NeedsLand(self, owner)) != (self == owner);

    /// <summary>A pick that takes a card off the top of a library: an opponent loses the card that helps them most, the bot
    /// its own that helps least. A "you may" is answered no when the move would do the opposite.</summary>
    internal static bool TryTakeAway(GameContext? game, IReadOnlyList<ICard> cards, bool optional, out ICard? pick)
    {
        pick = null;
        if (game?.LibraryDistribution?.TakesAway != true || cards is not [{ Owner: { } owner }, ..]) return false;
        var needsLand = NeedsLand(game.Self, owner);
        var own = owner == game.Self;
        pick = own ? cards.MinBy(Worth) : cards.MaxBy(Worth);
        if (optional && Helps(pick!, needsLand) == own) pick = null;
        return true;

        (bool, int) Worth(ICard card) => (Helps(card, needsLand), SacrificeTradePolicy.CardValue(card));
    }

    // Only what every player can see counts for another player: their lands, not their hand.
    private static int LandsMissing(Player self, Player player) => OutsideCardPolicy.ShortOfLands
        - player.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand)
        - (self == player ? player.Zones.Hand.CardsView.Count(OutsideCardPolicy.IsLand) : 0);

    private static bool NeedsLand(Player self, Player player) => LandsMissing(self, player) > 0;

    private static bool Helps(ICard card, bool needsLand) => OutsideCardPolicy.IsLand(card) == needsLand;

    internal static int Gain(Player viewer, Player owner, EffectDef.ReorderLibraryTop look)
    {
        if (!owner.IsInGame) return 0;
        var library = owner.Zones.Library.CardsView;
        var amount = look.Amount is { } counted ? AmountForecast.For(counted, viewer) ?? 1 : look.Count;
        var count = Math.Min(amount, library.Count);
        if (count <= 0) return 0;
        var takes = look.Pick is { TakesAway: true };
        // Taking the best of an opponent's cards helps. Of its own the bot would lose one.
        if (takes && owner == viewer) return -CreatureSacrificeActivationPolicy.PointsPerCard;
        var needsLand = takes && NeedsLand(viewer, owner);
        for (var index = 0; index < count; index++)
            if (!HiddenZoneReveals.KnowsLibraryOrder(library[index], viewer) || takes && Helps(library[index], needsLand))
                // Its own next draws are worth more to the bot than what it learns about another player's.
                return owner == viewer && !look.LeaveOrder ? 2 : 1;
        return 0;
    }

    internal static IReadOnlyList<object>? Choose(GameContext? game, ChoiceRequest request)
    {
        if (request.Intent.HasAny(BotIntent.GraveyardToHand) && request.Chooser is { } chooser)
            return MillHandPolicy.BestReturns(chooser, request.Candidates.OfType<ICard>().ToArray(), request.Max);
        if (game?.LibraryDistribution?.ChoosesKind == true && request.Kind == ChoiceKind.PickOne)
        {
            var land = OutsideCardPolicy.NeedsLand(game.Self,
                game.Self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand));
            return request.Candidates.Contains(land ? "land" : "creature")
                ? [land ? "land" : "creature"] : null;
        }
        if (game?.LibraryDistribution?.ToBattlefield == true && request.Kind == ChoiceKind.PickN)
            return BattlefieldTopSelection.Choose(game.Self, request);
        if (game?.LibraryDistribution?.ToHandFromTop != true || request.Kind != ChoiceKind.PickN
            || request.Candidates is not { } eligible) return null;

        var needsLand = OutsideCardPolicy.NeedsLand(game.Self, game.Self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand));
        var ranked = Ranked(game.Self, eligible.OfType<ICard>(), needsLand ? 1 : 0);
        return request.LibrarySlots?.Take(ranked, request.Max) ?? ranked.Take(request.Max).ToArray();
    }

    // The most useful first, with so many lands before every spell. Equal cards keep their order.
    private static ICard[] Ranked(Player player, IEnumerable<ICard> cards, int landsFirst)
    {
        var (lands, colors) = OutsideCardPolicy.ManaFor(player);
        // Then what the lands pay for by the next turn, the bigger spell first, then the cheapest of what they can't pay
        // for yet, and a further land last.
        var ranked = new List<(ICard Card, int Rank, int Order)>();
        foreach (var card in cards)
        {
            if (OutsideCardPolicy.IsLand(card) && landsFirst-- > 0)
            {
                ranked.Add((card, 3, 0));
                continue;
            }

            // The mana spent on this very look is back next turn, so "payable now" and "payable next turn" are one rank.
            var rank = Math.Min(2, OutsideCardPolicy.Rank(player, card, lands, colors, nextTurn: false));
            var price = (card as Card)?.ManaCostValue.CheapestTotal ?? 0;
            ranked.Add((card, rank, rank == 2 ? price : -price));
        }

        return [.. ranked.OrderByDescending(choice => choice.Rank).ThenByDescending(choice => choice.Order)
            .Select(choice => choice.Card)];
    }

    // A look that can be made every turn leaves its controller this many cards to draw.
    private const int LibraryReserve = 10;

    internal static int Gain(GameContext game, EffectDef.LookAssignments look, ICard source)
    {
        var player = game.Self;
        var probe = new LibraryTakeProbe(player, source, X: 1, game, []);
        var kept = look.CardsKept(probe, player);
        if (kept == 0 || player.Zones.Library.Count <= look.CardsTakenFromLibrary(probe, player)) return 0;
        if (look.Destination == EffectDef.LookDestination.Battlefield)
            return BattlefieldTopSelection.Forecast(look, player, kept);
        var fullGain = kept * CreatureSacrificeActivationPolicy.PointsPerCard;
        if (look.Take == EffectDef.TopTake.Numbered || !look.RestrictsKinds) return fullGain;
        // Estimate from the public size of the prefix. Its actual cards are still hidden.
        var seen = Math.Min(player.Zones.Library.Count, look.Count.Printed ?? 1);
        return Math.Min(fullGain, (seen * CreatureSacrificeActivationPolicy.PointsPerCard + 2) / 3);
    }

    internal static ICard? PickTimedExile(Player self, IReadOnlyList<ICard> eligible, LibraryDistributionPick pick)
    {
        var from = pick.PlayableFromExile.Count == 0 ? eligible : pick.PlayableFromExile;
        return from.Count > 1 ? OutsideCardPolicy.Best(self, from, pick.PlayedNextTurn) : Pick(self, from);
    }

    /// <summary>Whether the window holds a main phase after the player's lands untap again (CR 502.3).</summary>
    internal static bool ReachesNextTurn(GameContext game, Player player, ExilePlayExpiry expiry) =>
        expiry == ExilePlayExpiry.EndOfYourNextTurn || expiry == ExilePlayExpiry.UntilYourNextEndStep
            && !(game.ActivePlayer == player && game.CurrentPhase is { } step && step < StepStateType.End);

    // Every card exiled unseen is a draw step less to win in (CR 504.1, 704.5b).
    private const int DrawsKept = 5;

    /// <summary>Whether exiling the top cards leaves a library to go on with. X is what the caster would announce, one at least.</summary>
    internal static bool KeepsLibrary(GameContext game, EffectDef? effect, int x = 1)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.All(step => KeepsLibrary(game, step, x));
        if (effect is not EffectDef.ExileTopForPlay exile) return true;
        var left = game.Self.Zones.Library.Count - PairedDrawPolicy.CommittedTakes(game, game.Self);
        return left > 0 && (left - (exile.Count is QuantityDef.Fixed count ? count.Value : x) >= DrawsKept
            || game.Self.Replacements?.SavesFromEmptyLibrary(game.Self) == true);
    }

    internal static bool HasMainInWindow(GameContext game, Player player, ExilePlayExpiry expiry) =>
        expiry == ExilePlayExpiry.EndOfYourNextTurn
        || game.ActivePlayer == player && game.CurrentPhase is { } step && step < StepStateType.End
        || expiry == ExilePlayExpiry.UntilYourNextEndStep;

    // Before the look, only counts are public.
    internal static int Gain(GameContext game, EffectDef.LookAndTakeToHand look) =>
        game.Self.Zones.Library.Count > (look.Reveals ? look.Count : 1)
            ? CreatureSacrificeActivationPolicy.PointsPerCard : 0;

    internal static int Gain(GameContext game, EffectDef.ExileTopForPlay exile)
    {
        if (exile.Count is not QuantityDef.Fixed count
            || game.CurrentPhase is not null && !HasMainInWindow(game, game.Self, exile.Expiry)) return 0;
        var cards = Math.Min(exile.ChooseOne ? 1 : count.Value, game.Self.Zones.Library.Count);
        // Use only the public count. A top card with a deadline is worth less than a card in hand.
        // One that waits for the next turn's lands and land play is worth nearly a card in hand.
        return Math.Max(0, cards) * (exile.Expiry == ExilePlayExpiry.EndOfYourNextTurn
            ? CreatureSacrificeActivationPolicy.PointsPerCard - 1 : CreatureSacrificeActivationPolicy.PointsPerCard / 2);
    }

    internal static bool Allows(GameContext game, IActivatedAbility ability)
    {
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand { Count: 1 } single } })
            return IsTheMoment(game, ability) && TopCardWorth.CanLook(game, single, ability);

        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.ReorderLibraryTop order } } activation)
        {
            // Until the look on the stack resolves, another shows nothing more.
            if (game.Stack.GetAll().Any(waiting => waiting is ActivatedAbility pending && ReferenceEquals(pending.Source, ability.Source)))
                return false;
            var orderGain = order.Owner is Drawers.Target ? InstructionWorth.OfActivation(activation, game)?.Value ?? 0
                : Gain(game.Self, game.Self, order);
            if (orderGain == 0) return false;
            return !ability.Costs.Any(cost => cost is ManaCostCost)
                || ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal == 0
                || game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
        }
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.ExileTopForPlay exile } })
            return KeepsLibrary(game, exile) && HasMainInWindow(game, game.Self, exile.Expiry)
                && (TreasureExileActivationPolicy.Judges(ability) || (exile.Expiry == ExilePlayExpiry.EndOfYourNextTurn
                    ? IsTheMoment(game, ability) : TreasureExileActivationPolicy.CanUseThisTurn(ability, game)));
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand or EffectDef.LookAssignments } frame,
                Source: ICard source,
            } lookAbility) return true;
        var gain = frame.Effect is EffectDef.LookAndTakeToHand look ? Gain(game, look)
            : Gain(game, (EffectDef.LookAssignments)frame.Effect, source);
        if (gain == 0) return false;
        var x = ActivationX(game, lookAbility);
        if (x == 0) return false;
        if (frame.Effect is EffectDef.LookAssignments { Destination: EffectDef.LookDestination.Battlefield } entry)
            return ability.IsSorcerySpeed ? IsTheMoment(game, ability) : BattlefieldTopSelection.IsTheMoment(game, entry);
        if (x is not null && !IsTheMoment(game, ability)) return false;

        // CR 704.5b. One more card a turn is not worth the last turns of the game.
        if (frame.Effect is EffectDef.LookAssignments repeated && !frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.DiscardSelf)
            && game.Self.Zones.Library.Count - repeated.CardsTakenFromLibrary(new(game.Self, source, X: x ?? 1, game, []), game.Self)
                < LibraryReserve) return false;

        // A spell given up for another card is worth its own while the bot can soon cast it.
        if (frame.Costs.Any(cost => cost is CostDef.DiscardSelf) && !IsFarFromCast(source, game.Self)) return false;

        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf) && source is Permanent permanent
            && CurrentCharacteristics.HasType(source, CardType.Land)
            && ObjectCostActivationPolicy.NeedsTheLand(permanent, game.Self)) return false;

        if (!ability.Costs.Any(cost => cost is ManaCostCost)
            || ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal == 0) return true;

        return IsTheMoment(game, ability);
    }

    internal static int? ActivationX(GameContext game, ActivatedAbility ability)
    {
        if (ability.Definition is not ActivatedAbilityDef { Effect: EffectDef.LookAssignments { ReadsAnnouncedX: true } })
            return null;
        var self = game.Self;
        var largest = game.SuggestedActivationX ?? ActivationTargetPreview.LargestX(ability, game, self.Game?.Services.Effects) ?? 0;
        return Math.Clamp(largest, 0, self.Zones.Library.Count);
    }

    /// <summary>The lands the bot has, in play and in its own hand, leave the card more than three short of its mana value.
    /// Until then it is worth less in hand than another card.</summary>
    internal static bool IsFarFromCast(ICard card, Player self) =>
        SpellManaValue.Of(card) - self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand)
            - self.Zones.Hand.CardsView.Count(OutsideCardPolicy.IsLand) > 3;

    // CR 307.5, 513. What is used next turn at instant speed can wait until the end step before our untap.
    private static bool IsTheMoment(GameContext game, IActivatedAbility ability) => ability.IsSorcerySpeed
        ? ReferenceEquals(game.ActivePlayer, game.Self) && game.CurrentPhase is { } phase && phase.IsMain() && game.Stack.IsEmpty
        : game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
}
