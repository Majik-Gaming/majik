using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Value of an untargeted return, in public battlefield terms (CR 400.3, 111.8).</summary>
internal static class ReturnPricePolicy
{
    // Prices have a fixed printed ceiling. Select only the prefix that a bot
    // can use, in bounded passes over the candidates.
    internal static List<ICard> Preferred(IEnumerable<Permanent> candidates, Player payer, int count)
    {
        var cards = candidates.ToList<ICard>();
        if (cards.Count <= count) return cards;
        for (var i = 0; i < count; i++)
        {
            var best = i;
            var value = GivingUp((Permanent)cards[i], payer);
            for (var j = i + 1; j < cards.Count; j++)
            {
                var candidate = GivingUp((Permanent)cards[j], payer);
                if (candidate >= value) continue;
                best = j;
                value = candidate;
            }
            (cards[i], cards[best]) = (cards[best], cards[i]);
        }
        return cards;
    }

    internal static int GivingUp(Permanent card, Player payer)
    {
        var value = SacrificeTradePolicy.Value(card);
        if (ContextOpponents.AreOpposed(payer, card.Controller))
            return (card.IsToken ? -value : -Math.Max(1, value / 2)) + ReplayValue(card);
        if (card.IsToken || card.Owner != payer) return Math.Max(3, value);
        if (SacrificeSituation.IsDoomed(card) || SacrificeSituation.IsAboutToBeStolen(card, payer))
            return -value;
        if (CurrentCharacteristics.HasType(card, CardType.Land))
            return card.IsTapped ? 1 : 2;
        return Math.Max(1, (value + 1) / 2) - ReplayValue(card);
    }

    // An immediate entry effect can be useful again once this card can be cast from hand.
    // Only payoffs that do not choose other objects are estimated here.
    private static int ReplayValue(Permanent card)
    {
        if (card.Owner is not { } owner || card.IsToken) return 0;
        return Math.Min(3, EntryReturnPolicy.ImmediateEntryValue(card, owner, includeDraws: true));
    }

    internal static bool Keeps(Player payer, Permanent entrant, ReturnPermanentYouControlCost price)
    {
        var chosen = price.EligibleCards(payer).OfType<Permanent>().Take(price.CardCount).ToList();
        var value = CurrentCharacteristics.HasType(entrant, CardType.Land) ? 4 : SacrificeTradePolicy.Value(entrant);
        return chosen.Count == price.CardCount && chosen.All(card => !ReferenceEquals(card, entrant))
            && chosen.Sum(card => GivingUp(card, payer)) < value;
    }

    internal static bool SurvivesEntry(Permanent entrant, Player payer, CostDef.ReturnPermanents price) =>
        Keeps(payer, entrant, Bind(price, entrant, payer));

    internal static bool WorthActivating(Permanent card, Player payer, CostDef.ReturnPermanents price, EffectDef benefit) =>
        Worth(Bind(price, card, payer), payer, card, benefit) > 0;

    internal static bool BuysBenefit(PaymentOffer offer, ReturnPermanentYouControlCost price) =>
        offer is { Source: Permanent source, ConditionalEffect.Effect.Then: { } benefit }
        && Worth(price, offer.Payer, source, benefit) > 0;

    private static int Worth(ReturnPermanentYouControlCost price, Player payer, Permanent source, EffectDef benefit)
    {
        var chosen = price.EligibleCards(payer).OfType<Permanent>().Take(price.CardCount).ToList();
        if (chosen.Count != price.CardCount) return 0;
        var reward = benefit switch
        {
            EffectDef.GainLife { Amount: QuantityDef.Fixed fixedLife } when PaymentOfferPolicy.LowAfterLoss(payer, 0) => fixedLife.Value,
            EffectDef.RestrictCombat when source.Controller == payer => Math.Max(0, source.GetEffectivePower()),
            EffectDef.GrantKeywords when source.Controller == payer && SacrificeSituation.IsDoomed(source)
                => SacrificeTradePolicy.Value(source),
            _ => 0,
        };
        return reward - chosen.Sum(card => GivingUp(card, payer));
    }

    internal static int ChosenReturnWorth(EffectDef.ReturnChosenToOwnersHand returned, GameContext game)
    {
        var score = 0;
        var scope = new LiveScope(null, game.Self, game.Self.Game?.Services.Effects);
        foreach (var player in game.AllPlayers)
        {
            if (!player.IsInGame) continue;
            var candidates = returned.CandidatesOf(player, scope);
            if (candidates.Count == 0 || candidates[0] is not Permanent card) continue;
            var value = GivingUp(card, player);
            score += ContextOpponents.AreOpposed(game.Self, player) ? value : -value;
        }
        return score;
    }

    private static ReturnPermanentYouControlCost Bind(CostDef.ReturnPermanents price, Permanent card, Player payer) =>
        (ReturnPermanentYouControlCost)price.Bind(new CostContext(card, payer) { Resolving = true });
}
