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

        var own = self == owner;
        var needsLand = NeedsLand(self, owner);
        var first = new List<object>();
        var later = new List<object>();
        foreach (var item in request.Candidates)
        {
            var good = CurrentCharacteristics.HasType((ICard)item, CardType.Land) == needsLand;
            (good == own ? first : later).Add(item);
        }
        first.AddRange(later);
        return first;
    }

    internal static bool ShouldShuffle(Player self, ICard? top)
    {
        if (top?.Owner is not { } owner || owner.Zones.Library.Count < 2) return false;
        var good = CurrentCharacteristics.HasType(top, CardType.Land) == NeedsLand(self, owner);
        return good != (self == owner);
    }

    private static bool NeedsLand(Player self, Player controller) =>
        controller.Zones.Battlefield.CardsView.Count(card => CurrentCharacteristics.HasType(card, CardType.Land)) < 3
        && (self != controller || !self.Zones.Hand.CardsView.Any(card => CurrentCharacteristics.HasType(card, CardType.Land)));

    internal static int Gain(Player viewer, Player owner, EffectDef.ReorderLibraryTop look)
    {
        if (!owner.IsInGame) return 0;
        var library = owner.Zones.Library.CardsView;
        var amount = look.Amount is { } counted ? AmountForecast.For(counted, viewer) ?? 1 : look.Count;
        var count = Math.Min(amount, library.Count);
        if (count <= 0) return 0;
        if (look.Placement == EffectDef.TopCardPlacement.Exile) return owner != viewer ? 1 : 0;
        for (var index = 0; index < count; index++)
            if (!HiddenZoneReveals.KnowsLibraryOrder(library[index], viewer)) return 1;
        return 0;
    }

    internal static IReadOnlyList<object>? Choose(GameContext? game, ChoiceRequest request)
    {
        if (game?.LibraryDistribution?.ToHandFromTop != true || request.Kind != ChoiceKind.PickN
            || request.Candidates is not { } eligible) return null;

        var player = game.Self;
        var (lands, colors) = OutsideCardPolicy.ManaFor(player);
        var needsLand = OutsideCardPolicy.NeedsLand(player, lands);
        var ranks = new List<ICard>?[5];
        foreach (var card in eligible.OfType<ICard>())
        {
            var rank = OutsideCardPolicy.Rank(player, card, lands, colors);
            if (needsLand && OutsideCardPolicy.IsLand(card))
            {
                rank = ranks[4] is null ? 4 : rank;
            }

            (ranks[rank] ??= []).Add(card);
        }

        return ranks.Reverse().OfType<List<ICard>>().SelectMany(cards => cards).Take(request.Max).ToArray();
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
