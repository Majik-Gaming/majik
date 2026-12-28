using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    // Keep the mana for the most expensive worthwhile follow-up the bot can fund beside the
    // current spell. Only its own hand is visible; the payment probe conservatively uses mana
    // without spending restrictions when it cannot reserve particular units for a later spell.
    internal static ManaCost? SquadFollowUp(CastProposal casting, CastDryContext context, PaymentContext payment,
        bool excludeVariableMana = false)
    {
        var current = DetermineTotalCost.Cheapest(casting, context);
        if (current.Spend.HasReservations) return null;
        return ManaForFollowUp(context.Game, casting.Card, current.Match, payment, excludeVariableMana);
    }

    internal static ManaCost? ManaForFollowUp(GameContext game, ICard? source, ManaCost current,
        PaymentContext payment, bool excludeVariableMana, ICard? spentSource = null)
    {
        var self = game.Self;
        ManaCost? best = null;
        foreach (var card in self.Zones.Hand.CardsView)
        {
            if (ReferenceEquals(card, source) || CurrentCharacteristics.HasType(card, CardType.Land)
                || !CardData.CardImplementation.IsPlayable(card, out _)) continue;
            if (excludeVariableMana && ManaCost.Parse(card.ManaCost ?? "").HasX) continue;
            if (!game.IsOwnMainPhase(self) && !CurrentCharacteristics.HasType(card, CardType.Instant)
                && !card.Abilities.OfType<Abilities.KeywordAbility>().Any(k => k.Keyword == "Flash")) continue;
            var next = CostReduction.GetEffectiveCost(card, self, game.AllPlayers, baseCost: null,
                activePlayer: game.ActivePlayer);
            if (next.CheapestTotal <= (best?.CheapestTotal ?? 0)) continue;
            var definition = game.SpellDefinitions?.Invoke(card, self);
            // A setup spell needs a later cast of its own. Asking whether it would do anything can ask us again.
            if (OnlyPreparesACast(definition?.Effect)
                || (excludeVariableMana && AnnouncedTokenPolicy.MakesTokens(definition?.Effect))
                || !CanFundBoth(payment.Search, self, current, next, spentSource)) continue;
            if (WorthMaking(game, card, alternative: null, free: false, definition)) best = next;
        }
        return best;
    }
}
