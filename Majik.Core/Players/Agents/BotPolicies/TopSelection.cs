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

    internal static IReadOnlyList<object>? Choose(GameContext? game, ChoiceRequest request)
    {
        if (game?.LibraryDistribution?.ToHandFromTop != true || request.Kind != ChoiceKind.PickN
            || request.Candidates is not { } eligible) return null;

        var player = game.Self;
        var (lands, colors) = OutsideCardPolicy.ManaFor(player);
        var landFirst = OutsideCardPolicy.NeedsLand(player, lands);
        // One land while the bot is short of them, then what its lands pay for by the next turn, the bigger spell first,
        // then the cheapest of what they can't pay for yet, and a further land last.
        var ranked = new List<(ICard Card, int Rank, int Order)>();
        foreach (var card in eligible.OfType<ICard>())
        {
            if (landFirst && OutsideCardPolicy.IsLand(card))
            {
                landFirst = false;
                ranked.Add((card, 3, 0));
                continue;
            }

            // The mana spent on this very look is back next turn, so "payable now" and "payable next turn" are one rank.
            var rank = Math.Min(2, OutsideCardPolicy.Rank(player, card, lands, colors));
            var price = (card as Card)?.ManaCostValue.CheapestTotal ?? 0;
            ranked.Add((card, rank, rank == 2 ? price : -price));
        }

        return ranked.OrderByDescending(choice => choice.Rank).ThenByDescending(choice => choice.Order)
            .Take(request.Max).Select(choice => (object)choice.Card).ToArray();
    }

    // A look that can be made every turn leaves its controller this many cards to draw.
    private const int LibraryReserve = 10;

    internal static int Gain(GameContext game, EffectDef.LookAssignments look, ICard source)
    {
        var player = game.Self;
        var probe = new LibraryTakeProbe(player, source, X: 1, game, []);
        var kept = look.CardsKept(probe, player);
        return kept == 0 || player.Zones.Library.Count <= look.CardsTakenFromLibrary(probe, player)
            ? 0 : kept * CreatureSacrificeActivationPolicy.PointsPerCard;
    }

    // Before the look, only counts are public.
    internal static int Gain(GameContext game, EffectDef.LookAndTakeToHand look) =>
        game.Self.Zones.Library.Count > (look.Reveals ? look.Count : 1)
            ? CreatureSacrificeActivationPolicy.PointsPerCard : 0;

    internal static bool Allows(GameContext game, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand or EffectDef.LookAssignments } frame,
                Source: ICard source,
            }) return true;
        var gain = frame.Effect is EffectDef.LookAndTakeToHand look ? Gain(game, look)
            : Gain(game, (EffectDef.LookAssignments)frame.Effect, source);
        if (gain == 0) return false;

        // CR 704.5b. One more card a turn is not worth the last turns of the game.
        if (frame.Effect is EffectDef.LookAssignments repeated && !frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.DiscardSelf)
            && game.Self.Zones.Library.Count - repeated.CardsTakenFromLibrary(new(game.Self, source, X: 1, game, []), game.Self)
                < LibraryReserve) return false;

        // A spell given up for another card is worth its own while the bot can soon cast it.
        if (frame.Costs.Any(cost => cost is CostDef.DiscardSelf) && !IsFarFromCast(source, game.Self)) return false;

        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf) && source is Permanent permanent
            && CurrentCharacteristics.HasType(source, CardType.Land)
            && ObjectCostActivationPolicy.NeedsTheLand(permanent, game.Self)) return false;

        if (!ability.Costs.Any(cost => cost is ManaCostCost)
            || ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal == 0) return true;

        // CR 307.5, 513. An instant-speed look can wait until the end step before our untap.
        return ability.IsSorcerySpeed
            ? ReferenceEquals(game.ActivePlayer, game.Self) && game.CurrentPhase is { } phase && phase.IsMain() && game.Stack.IsEmpty
            : game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
    }

    /// <summary>The lands the bot has, in play and in its own hand, leave the card more than three short of its mana value.
    /// Until then it is worth less in hand than another card.</summary>
    internal static bool IsFarFromCast(ICard card, Player self) =>
        SpellManaValue.Of(card) - self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand)
            - self.Zones.Hand.CardsView.Count(OutsideCardPolicy.IsLand) > 3;
}
