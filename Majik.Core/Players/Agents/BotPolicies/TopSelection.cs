using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Game;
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

    internal static IReadOnlyList<object>? OrderTop(Player? self, ChoiceRequest request)
    {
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
        if (game?.LibraryDistribution?.ToHandFromTop != true || request.Kind != ChoiceKind.PickN
            || request.Candidates is not { } eligible) return null;

        var needsLand = OutsideCardPolicy.NeedsLand(game.Self, game.Self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand));
        return Ranked(game.Self, eligible.OfType<ICard>(), needsLand ? 1 : 0).Take(request.Max).ToArray();
    }

    // The most useful first, with so many lands before every spell. Equal cards keep their order.
    private static ICard[] Ranked(Player player, IEnumerable<ICard> cards, int landsFirst)
    {
        var (lands, colors) = OutsideCardPolicy.ManaFor(player);
        var ranks = new List<ICard>?[5];
        foreach (var card in cards)
            (ranks[OutsideCardPolicy.IsLand(card) && landsFirst-- > 0 ? 4
                : OutsideCardPolicy.Rank(player, card, lands, colors)] ??= []).Add(card);
        return [.. ranks.Reverse().OfType<List<ICard>>().SelectMany(ranked => ranked)];
    }

    internal static int Gain(GameContext game, EffectDef.LookAssignments look, ICard source)
    {
        var player = game.Self;
        var available = player.Zones.Library.Count;
        var below = look.Remainder is EffectDef.LookRemainder.ChosenBottom or EffectDef.LookRemainder.RandomBottom;
        var count = look.Count.Printed ?? (look.Count.CanReadForPlayer ? look.Count.For(player) : (source as Card)?.ManaCostValue.CheapestTotal ?? 0);
        var taken = Math.Min(look.Keep.Printed ?? 1, count);
        if (taken <= 0 || available <= (below ? taken : count)) return 0;
        return taken * CreatureSacrificeActivationPolicy.PointsPerCard;
    }

    // Before the look, only counts are public.
    internal static int Gain(GameContext game, EffectDef.LookAndTakeToHand look) =>
        game.Self.Zones.Library.Count > (look.Reveals ? look.Count : 1)
            ? CreatureSacrificeActivationPolicy.PointsPerCard : 0;

    internal static bool Allows(GameContext game, IActivatedAbility ability)
    {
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
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand or EffectDef.LookAssignments } frame,
                Source: Permanent source,
            }) return true;
        var gain = frame.Effect is EffectDef.LookAndTakeToHand look ? Gain(game, look)
            : Gain(game, (EffectDef.LookAssignments)frame.Effect, source);
        if (gain == 0) return false;

        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)
            && CurrentCharacteristics.HasType(source, CardType.Land)
            && ObjectCostActivationPolicy.NeedsTheLand(source, game.Self)) return false;

        if (!ability.Costs.Any(cost => cost is ManaCostCost)
            || ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal == 0) return true;

        // CR 307.5, 513. An instant-speed look can wait until the end step before our untap.
        return ability.IsSorcerySpeed
            ? ReferenceEquals(game.ActivePlayer, game.Self) && game.CurrentPhase is { } phase && phase.IsMain() && game.Stack.IsEmpty
            : game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
    }
}
