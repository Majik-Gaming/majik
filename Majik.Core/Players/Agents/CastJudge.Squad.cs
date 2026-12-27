using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    // Keep the mana for the most expensive worthwhile follow-up the bot can fund beside the
    // current spell. Only its own hand is visible; the payment probe conservatively uses mana
    // without spending restrictions when it cannot reserve particular units for a later spell.
    internal static ManaCost? SquadFollowUp(CastProposal casting, CastDryContext context, PaymentContext payment)
    {
        var self = casting.Caster;
        var game = context.Game;
        var current = DetermineTotalCost.Cheapest(casting, context);
        if (current.Spend.HasReservations) return null;
        ManaCost? best = null;
        foreach (var card in self.Zones.Hand.CardsView)
        {
            if (ReferenceEquals(card, casting.Card) || CurrentCharacteristics.HasType(card, CardType.Land)
                || !CardData.CardImplementation.IsPlayable(card, out _)) continue;
            if (!game.IsOwnMainPhase(self) && !CurrentCharacteristics.HasType(card, CardType.Instant)
                && !card.Abilities.OfType<Abilities.KeywordAbility>().Any(k => k.Keyword == "Flash")) continue;
            var next = CostReduction.GetEffectiveCost(card, self, game.AllPlayers, baseCost: null,
                activePlayer: game.ActivePlayer);
            if (next.CheapestTotal <= (best?.CheapestTotal ?? 0) || !WorthMaking(game, card, alternative: null, free: false))
                continue;
            if (CanFundBoth(payment.Search, self, current.Match, next)) best = next;
        }
        return best;
    }
}
