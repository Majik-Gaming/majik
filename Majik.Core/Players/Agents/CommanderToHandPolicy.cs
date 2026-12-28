using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>Weigh a command-zone move to hand using public commanders and the acting seat's own cards (CR 903.8).</summary>
internal static class CommanderToHandPolicy
{
    internal static bool Worth(GameContext view, object source)
    {
        var self = view.Self;
        if (source is not ICard land || self.Game is not { } game) return false;
        var payment = PaymentContext.For(self);
        var withoutSource = payment with { Exclude = land };
        foreach (var candidate in self.Zones.Command.CardsView)
        {
            if (candidate is not Card commander || !EffectDef.PutOwnedCommander.CanChoose(commander, self)
                || game.Commanders.TaxOn(commander, self) < CommanderState.TaxPerCast && !CanPutFromHand(view, commander, withoutSource))
                continue;
            if (NeedsSource(commander)) continue;
            foreach (var card in self.Zones.Hand.CardsView)
                if (NeedsSource(card)) return false;
            return true;
        }
        return false;

        bool NeedsSource(ICard card)
        {
            if (CurrentCharacteristics.HasType(card, CardType.Land) || string.IsNullOrEmpty(card.ManaCost)) return false;
            var cost = TotalCost.OfMana(ManaCost.Parse(card.ManaCost), ManaSpendContext.ForProspectiveCast(card, self));
            return !Payment.IsPayable(cost, withoutSource) && Payment.IsPayable(cost, payment);
        }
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
