using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Weigh a command-zone move to hand using public commanders and the acting seat's own cards (CR 903.8).</summary>
internal static class CommanderToHandPolicy
{
    internal static bool Worth(GameContext view, object source)
    {
        var self = view.Self;
        if (source is not ICard land || self.Game is not { } game) return false;
        // CR 505.1, 106.4. Use this main phase or the immediately preceding end step.
        // For the next turn, count available sources and never carry floating mana across steps.
        if (!view.Stack.IsEmpty || !(view.IsOwnMainPhase(self) || NextTurn(view))) return false;
        var commanders = self.Zones.Command.CardsView.Where(card =>
            card is Card candidate && EffectDef.PutOwnedCommander.CanChoose(candidate, self));
        if (Preferred(self, commanders) is not Card commander) return false;

        var payment = PaymentContext.For(self);
        var withoutSource = payment with { Exclude = land };
        var canCast = game.Commanders.TaxOn(commander, self) >= CommanderState.TaxPerCast
            && view.SpellDefinitions?.Invoke(commander, self)?.AdditionalCosts is not { Count: > 0 }
            && ManaForCast(commander) is { } cost && Payment.IsPayable(cost, withoutSource);
        if (!canCast && !CanPutFromHand(view, commander, withoutSource)) return false;

        return !self.Zones.Hand.CardsView.Any(NeedsSource);

        TotalCost? ManaForCast(ICard card) =>
            CurrentCharacteristics.HasType(card, CardType.Land) || UnpayableCost.Applies(card, way: null)
                ? null : TotalCost.OfMana(
                    CostReduction.GetEffectiveCost(card, self, view.AllPlayers, baseCost: null, activePlayer: self),
                    ManaSpendContext.ForProspectiveCast(card, self));

        bool NeedsSource(ICard card) => ManaForCast(card) is { } handCost
            && !Payment.IsPayable(handCost, withoutSource) && Payment.IsPayable(handCost, payment);
    }

    internal static ICard? Preferred(Player player, IEnumerable<ICard> candidates) =>
        candidates.MaxBy(card => player.Game?.Commanders.TaxOn(card, player) ?? 0);

    private static bool NextTurn(GameContext view)
    {
        if (view.CurrentPhase != StepStateType.End || ReferenceEquals(view.ActivePlayer, view.Self)
            || view.Self.ManaPool.Total != 0 || view.Self.Game?.Services.ExtraTurns.Pending != 0) return false;

        // CR 500.1, 800.4k. The following seat in turn order takes the turn, skipping departed players.
        var turnOrder = ApnapOrdering.Players(view.AllPlayers, view.ActivePlayer);
        for (var i = 1; i < turnOrder.Count; i++)
        {
            var next = turnOrder[i];
            if (!next.HasLost) return ReferenceEquals(next, view.Self);
        }
        return false;
    }

    private static bool CanPutFromHand(GameContext view, Card commander, PaymentContext withoutSource)
    {
        var self = view.Self;
        var offer = new OfferDryRun(view, self.Game?.Services.Effects);
        var remainingMana = new ManaAvailability(withoutSource);
        foreach (var card in self.Zones.Battlefield.CardsView)
        {
            if (ReferenceEquals(card, withoutSource.Exclude) || card is not Permanent { IsPresentOnBattlefield: true } permanent) continue;
            foreach (var ability in permanent.EffectiveAbilities)
                if (ability is ActivatedAbility
                    {
                        Definition: ActivatedAbilityDef { Effect: EffectDef.MayPutFromHand
                            { MaximumManaValue: null or QuantityDef.Fixed } entrant },
                    } activation
                    && entrant.IsEligible(commander, self, (entrant.MaximumManaValue as QuantityDef.Fixed)?.Value)
                    && !entrant.Eligible(self, (entrant.MaximumManaValue as QuantityDef.Fixed)?.Value).Any()
                    && offer.WhyNotActivate(activation) is null
                    && ActivationTotal.IsPayable(ActivationTotal.Of(Activatable.Of(activation), activation.Costs, self, []),
                        activation.Costs, withoutSource, remainingMana, permanent))
                    return true;
        }
        return false;
    }
}
