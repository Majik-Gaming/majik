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
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>When a bot gives up a source for good to have its commander in hand, where it costs no tax (CR 903.8). It must
/// be able to cast the commander from the hand this turn, or to put it in play with an ability of its own. While it can
/// still pay the tax, however high, the source stays: its mana is worth more over the rest of the game. A turn's other
/// spells come out of the same mana, so what they leave decides.</summary>
internal static class CommanderToHandPolicy
{
    internal static bool Worth(GameContext view, object source)
    {
        var self = view.Self;
        // CR 505.1. More sources untap before the next turn, so nothing is decided at another player's end step.
        if (source is not ICard land || !view.Stack.IsEmpty || !view.IsOwnMainPhase(self)) return false;
        var payment = PaymentContext.For(self);
        var withoutSource = payment with { Exclude = land };
        var commanders = self.Zones.Command.CardsView.Where(card =>
            card is Card candidate && EffectDef.PutOwnedCommander.CanChoose(candidate, self));
        if (Preferred(self, commanders, withoutSource) is not Card commander) return false;

        return (SavesTheCast(view, commander, payment, withoutSource) || CanPutFromHand(view, commander, withoutSource))
            && !self.Zones.Hand.CardsView.Any(card => CastableFromHand(self, card, payment)
                && !CastableFromHand(self, card, withoutSource));
    }

    /// <summary>The commander the bot takes, as it judges the move and again as it chooses: one it can cast from the hand
    /// before one it can't, then the one that costs most in the command zone.</summary>
    internal static ICard? Preferred(Player player, IEnumerable<ICard> candidates, PaymentContext? payment = null)
    {
        payment ??= PaymentContext.For(player);
        return candidates.MaxBy(card => (CastableFromHand(player, card, payment), Taxed(player, card).CheapestTotal));
    }

    private static bool SavesTheCast(GameContext view, Card commander, PaymentContext payment, PaymentContext withoutSource)
    {
        var self = view.Self;
        // An {X} commander looks payable at X = 0, a cast the bot then waits with (CR 107.3b).
        return !ManaCost.Parse(commander.ManaCost ?? "").HasX
            && CastableFromHand(self, commander, withoutSource)
            && view.SpellDefinitions?.Invoke(commander, self)?.AdditionalCosts is not { Count: > 0 }
            && ActionValidator.WhyCantCast(commander, self, face: null, announcedX: 0, alternative: null) is null
            && CastJudge.WorthMaking(view, commander, alternative: null, free: false)
            && (ActionValidator.WhyCantCastFrom(commander, self, ZoneType.Command) is not null
                || !Payment.IsPayable(TotalCost.OfMana(Taxed(self, commander), ManaSpendContext.ForProspectiveCast(commander, self)), payment));
    }

    private static ManaCost Taxed(Player player, ICard commander) =>
        CostReduction.TotalCost(commander, player, player.Game?.Players, activePlayer: player);

    private static bool CastableFromHand(Player player, ICard card, PaymentContext payment) =>
        !CurrentCharacteristics.HasType(card, CardType.Land) && !UnpayableCost.Applies(card, way: null)
        && Payment.IsPayable(TotalCost.OfMana(
            CostReduction.GetEffectiveCost(card, player, player.Game?.Players, baseCost: null, activePlayer: player),
            ManaSpendContext.ForProspectiveCast(card, player)), payment);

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
