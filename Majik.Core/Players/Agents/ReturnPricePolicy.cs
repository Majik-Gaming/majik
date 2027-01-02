using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;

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

    // CR 305.2. Save the life when the coming land play would otherwise go unused.
    // Only the payer's own decision may consult that player's hand.
    internal static bool CanReplayLand(Permanent card, Player payer) =>
        !card.IsToken && card.Owner == payer && CurrentCharacteristics.HasType(card, CardType.Land)
        && !payer.Zones.Hand.CardsView.Any(other => CurrentCharacteristics.HasType(other, CardType.Land));

    // An immediate entry effect can be useful again once this card can be cast from hand.
    // Only payoffs that do not choose other objects are estimated here.
    internal static int ReplayValue(Permanent card)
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

    internal static bool HoldsRecurringReturn(TriggeredAbilityDef trigger, GameContext game)
    {
        // CR 502.2, 503.1. The land may be tapped to cast this spell and untap before upkeep.
        if (trigger.When is TriggerDef.YourStep { Step: StepStateType.Upkeep }
            && trigger.Effect is EffectDef.MayPay { Who: null, Otherwise: EffectDef.SacrificeSource,
                Price: CostDef.ReturnPermanents { YouControl: true } price })
        {
            var kind = CostDef.ReturnPermanents.Named(price.Count, price.Noun)!;
            return SacrificeChoice.Controlled(game.Self).Where(kind.Matches).Take(price.Count).Count() < price.Count;
        }

        // Compare what each player stands to return before any optional life payment (CR 118.12a).
        var consequence = trigger.Effect is EffectDef.MayPay payment ? payment.Otherwise : trigger.Effect;
        return consequence is EffectDef.ReturnChosenToOwnersHand { Who: Drawers.TriggeringPlayer } returned
            && ChosenReturnWorth(returned, game) < 0;
    }

    internal static bool WorthActivating(Permanent card, GameContext game, CostDef.ReturnPermanents price, EffectDef benefit) =>
        Worth(Bind(price, card, game.Self), game.Self, card, benefit, game) > 0;

    internal static bool BuysBenefit(PaymentOffer offer, ReturnPermanentYouControlCost price) =>
        offer is { Source: Permanent source, ConditionalEffect: { Effect.Then: { } benefit, Probe.Game: var game } }
        && Worth(price, offer.Payer, source, benefit, game?.AsSeenBy(offer.Payer)) > 0;

    private static int Worth(ReturnPermanentYouControlCost price, Player payer, Permanent source, EffectDef benefit, GameContext? game)
    {
        var chosen = price.EligibleCards(payer).OfType<Permanent>().Take(price.CardCount).ToList();
        if (chosen.Count != price.CardCount) return 0;
        var value = benefit.HasInstructionValue && game is not null
            ? benefit.InstructionValue(game, source, null) : benefit.WorthReturningPermanent(payer, source);
        return value - chosen.Sum(card => GivingUp(card, payer));
    }

    internal static int ChosenReturnWorth(EffectDef.ReturnChosenToOwnersHand returned, GameContext game)
    {
        var score = 0;
        var scope = new LiveScope(null, game.Self, game.Self.Game?.Services.Effects);
        var own = returned.CandidatesOf(game.Self, scope);
        foreach (var player in game.AllPlayers)
        {
            if (!player.IsInGame) continue;
            var candidates = player == game.Self ? own : returned.CandidatesOf(player, scope);
            if (candidates.Count == 0 || candidates[0] is not Permanent card) continue;
            var value = GivingUp(card, player);
            if (!ContextOpponents.AreOpposed(game.Self, player))
            {
                score -= Math.Max(0, value);
                continue;
            }
            if (returned.Who is Drawers.Each && !card.IsToken
                && (ReplayValue(card) > 0 || !ChangesCombat(card, game, own.FirstOrDefault()))) continue;
            score += value;
        }
        return score;
    }

    private static bool ChangesCombat(Permanent card, GameContext game, ICard? leaving)
    {
        if (game.Combat?.DefenderOf(card) == game.Self) return true;
        if (game.ActivePlayer != game.Self || !game.CanPrepareForCombat) return false;
        var effects = game.Self.Game?.Services.Effects;
        return SacrificeChoice.Controlled(game.Self).Any(attacker => attacker != leaving
            && BlockLegality.CanAttack(attacker, out _, effects)
            && BlockLegality.CanBlock(card, attacker, effects));
    }

    internal static ReturnPermanentYouControlCost Bind(CostDef.ReturnPermanents price, Permanent card, Player payer) =>
        (ReturnPermanentYouControlCost)price.Bind(new CostContext(card, payer) { Resolving = true });
}
