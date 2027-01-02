using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// How a bot answers a <see cref="PaymentOffer"/> on its merits. Shared by the
/// client's bot (<c>BotPlayerAgent</c>) and the engine's built-in
/// <see cref="HeuristicBotAgent"/>. The engine asks only when the payer can
/// pay, so affordability is already settled here.
/// <list type="bullet">
/// <item>Losing the game (a Pact): always pay.</item>
/// <item>A spell countered (Mana Leak, Daze, ward): pay when the card kept is
/// worth the mana: its mana value plus two is at least the mana asked (a
/// card is worth more than one turn's spare mana). An ability: pay up to {2}.</item>
/// <item>A permanent sacrificed (echo, Stasis, Gateway Plaza): pay to keep a
/// land, or a permanent whose mana value plus one is at least the mana asked.</item>
/// <item>A permanent kept by discarding a card (Solitary Confinement): discard
/// while the hand has a card, as the card is built to be kept that way.</item>
/// <item>Life lost unless a card is discarded (Painful Quandary): discard when
/// the hand has two or more cards, or when the loss would take the bot below
/// 10 life; otherwise keep the last card and lose the life.</item>
/// <item>An opponent's benefit (Esper Sentinel's draw): pay {1} or less.</item>
/// <item>A benefit forgone ("you may pay ... If you do"): the effect's intent
/// decides, as before (an upside intent pays, a cost-to-decline does not), but the mana is kept when a card in hand
/// could use it first. For an optional fixed tap, the bot must be able to spare all the permanents
/// from combat. An optional sacrifice compares the benefit with the same permanent the picker would give up.</item>
/// </list>
/// A cost with parts other than mana is also paid to avoid losing the game.
/// Other consequences have their own rules for life and non-mana costs.
/// </summary>
public static class PaymentOfferPolicy
{
    public static bool ShouldPay(PaymentOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var mana = offer.Mana.CheapestTotal; // {2/W} as one (CR 107.4e)
        var life = offer.OtherCosts.OfType<Majik.Core.Costs.PayLifeCost>().Sum(c => c.Amount);
        var nonLife = offer.OtherCosts.Any(c => c is not Majik.Core.Costs.PayLifeCost);
        // Other parts the bot is willing to pay outside a lost game.
        var hasOther = nonLife || (life > 0 && LowAfterLoss(offer.Payer, life));
        // The non-mana part is only discards (Solitary Confinement, Painful Quandary).
        var discards = offer.OtherCosts.Count(c => c is Majik.Core.Costs.IChooseCardToDiscardCost);
        var onlyDiscards = discards > 0 && discards == offer.OtherCosts.Count;
        var hand = offer.Payer.Zones.Hand.Count;

        switch (offer.IfUnpaid)
        {
            case UnpaidConsequence.LoseGame:
                return true;

            case UnpaidConsequence.SpellCountered:
                if (onlyDiscards && offer.AtStake is Stack.IStackObject threatened)
                    return BotPolicies.CounterPaymentPolicy.KeepsFromCounter(threatened, mana);
                if (hasOther) return false;
                return offer.UsesLiveCounterValue && offer.AtStake is Stack.IStackObject target
                    ? BotPolicies.CounterPaymentPolicy.KeepsFromCounter(target, mana)
                    : KeepsFromCounter(mana, (offer.AtStake as Majik.Core.Spells.ISpell)?.Card);

            case UnpaidConsequence.SacrificePermanent:
                if (offer.Spend.IsCumulativeUpkeep)
                    return CumulativeUpkeepPolicy.ShouldPay(offer, mana, life, hasOther);
                return KeepPermanentPolicy.ShouldPay(offer, mana, discards, hand, hasOther);

            case UnpaidConsequence.OpponentBenefits:
                return !hasOther && mana <= 1;

            case UnpaidConsequence.BlightCreature:
                return !hasOther && offer.AtStake is int blight
                    && !ManaIsWantedForACard(offer.Payer, offer.Mana, mana, protectCheaperSpells: true)
                    && CheapestBlight(offer.Payer, blight, cost: false, fallback: 0) > 0;

            case UnpaidConsequence.LoseLife:
                if (offer.OtherCosts is [MinusCounterOnCreatureAdditionalCost { Blights: true } blightPrice]
                    && offer.AtStake is int avoided)
                    // A loss that ends the game is worth any creature. Far from it, life is worth less than the board.
                    return LifePayment.IsLethal(offer.Payer, avoided)
                        || CheapestBlight(offer.Payer, blightPrice.Count, cost: true, fallback: double.PositiveInfinity)
                            <= (LowAfterLoss(offer.Payer, avoided) ? avoided * 2.0 : avoided / 2.0);
                // Life against hand: never more life than the loss it avoids;
                // a discard while the hand can spare a card, or when the loss
                // would take the bot below 10 life.
                if (offer.AtStake is not int lost || (life > 0 && life >= lost) || mana > 2) return false;
                if (LowAfterLoss(offer.Payer, lost)) return true;
                if (onlyDiscards) return hand > discards && lost >= 3;
                return !nonLife && lost >= 4;

            case UnpaidConsequence.ReturnPermanent:
                return life > 0 && !LifePayment.IsLethal(offer.Payer, life)
                    && offer.AtStake is IReadOnlyList<ICard> { Count: > 0 } choices && choices[0] is Permanent cheapest
                    && !ReturnPricePolicy.CanReplayLand(cheapest, offer.Payer)
                    && ReturnPricePolicy.GivingUp(cheapest, offer.Payer) > (LowAfterLoss(offer.Payer, life) ? 4 : 1);

            case UnpaidConsequence.ForgoBenefit:
            default:
                if (mana == 0 && offer.OtherCosts is [MinusCounterOnCreatureAdditionalCost { Blights: true } offeredBlight])
                    return BlightReward(offer) > CheapestBlight(offer.Payer, offeredBlight.Count, cost: true,
                        fallback: double.PositiveInfinity);
                if (mana == 0 && offer.OtherCosts is [ReturnPermanentYouControlCost { Resolving: true } returned])
                    return ReturnPricePolicy.BuysBenefit(offer, returned);
                // An optional behold keeps the object but may disclose a hand card.
                // Ask for a benefit the bot understands.
                if (hasOther && (mana != 0 || offer.OtherCosts switch
                {
                    [BeholdAdditionalCost] => false,
                    [Costs.IChooseCardToDiscardCost price] when offer.CardsDrawn > 0 =>
                        !DiscardForDrawPolicy.WorthTheDraws(offer.Payer, price.EligibleDiscards(offer.Payer), offer.CardsDrawn),
                    [SacrificeFilteredCost { Resolving: true } sacrifice] =>
                        offer is not { ConditionalEffect.Effect: { } effect, SacrificeBenefit: { } context }
                        || effect.Then is not { } benefit || !SacrificeGain.WorthOfferedPrice(effect.Price, benefit, context, sacrifice),
                    [TapUntappedPermanentsCost { Requirement.Resolving: true } tap] =>
                        TapCostPolicy.SpareForResolution(offer.Payer, tap.EligibleToTap(offer.Payer)).Count < tap.Requirement.Count,
                    _ => true,
                })) return false;
                return offer.Intent.HasAny(BotIntent.Burn | BotIntent.Buff | BotIntent.Reanimate
                    | BotIntent.Token | BotIntent.Draw | BotIntent.CardAdvantage | BotIntent.Tutor
                    | BotIntent.Removal | BotIntent.Ramp | BotIntent.Heal)
                    && !ManaIsWantedForACard(offer.Payer, offer.Mana, mana);
        }
    }

    private static double CheapestBlight(Player payer, int count, bool cost, double fallback) =>
        Keywords.CounterActions.BlightCandidates(payer, count, cost)
            .Select(creature => BotPolicies.CounterActionPolicy.BlightLoss(creature, count)).DefaultIfEmpty(fallback).Min();

    internal static bool LowAfterLoss(Player payer, int lost) => payer.LifeTotal - lost < 10;

    private static int BlightReward(PaymentOffer offer) =>
        offer.ConditionalEffect is { Effect.Then: { } benefit, Probe: { Game: { } game, Source: var source } }
            ? benefit.UntargetedInstructionValue(game.AsSeenBy(offer.Payer), source) : 0;

    // Paying would leave the bot unable to cast a card in hand that costs at least as much mana and that it could cast
    // before it untaps: any card on its own turn, an instant or a card with flash on another's (CR 117.1a, 702.8a).
    internal static bool ManaIsWantedForACard(Player payer, ManaCost price, int mana, int minimumWorth = 0,
        bool protectCheaperSpells = false)
    {
        if (mana <= 0 || payer.Zones.Hand.Count == 0 || payer.Game is not { } game) return false;
        var ownTurn = ReferenceEquals(game.Services.Effects.ActivePlayer, payer);
        var sources = new ManaAvailability(PaymentContext.For(payer));
        var available = sources.Potential;
        return payer.Zones.Hand.GetCards().Any(card =>
        {
            if (CurrentCharacteristics.HasType(card, CardType.Land)) return false;
            var cost = PrintedCost(card);
            var minimum = cost.CheapestTotal;
            if (minimum < Math.Max(protectCheaperSpells ? 0 : mana, minimumWorth) || minimum > available) return false;
            if (!ownTurn && !CurrentCharacteristics.HasType(card, CardType.Instant)
                && !card.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>()
                    .Any(k => string.Equals(k.Keyword, "Flash", StringComparison.OrdinalIgnoreCase)))
                return false;

            // A spare land may be the wrong colour for the offer or for the spell.
            var spend = ManaSpendContext.ForProspectiveCast(card, payer);
            var before = sources.CanPayWithAnySource(cost, spend, card);
            // Preserve the bot's resources when the trade-off could not be checked.
            return before != ManaAffordability.Impossible && (minimum > available - mana
                || sources.CanPayWithAnySource(cost.Combine(price), spend, card) != ManaAffordability.Payable);
        });
    }

    /// <summary>Whether a bot pays this much mana to keep a spell, or an ability when <paramref name="spell"/> is null.</summary>
    internal static bool KeepsFromCounter(int mana, ICard? spell) => mana <= (spell is null ? 0 : ManaValue(spell)) + 2;

    internal static int ManaValue(ICard card) => PrintedCost(card).TotalValue;

    private static ManaCost PrintedCost(ICard card)
    {
        try { return ManaCost.Parse(card.ManaCost ?? ""); }
        catch (FormatException) { return ManaCost.Zero; }
        catch (ArgumentException) { return ManaCost.Zero; }
    }
}
